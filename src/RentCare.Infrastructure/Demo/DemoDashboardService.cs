using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Demo;

public sealed class DemoDashboardService(DemoDataStore store, ICurrentUserContext current, DemoOptions options)
    : DemoServiceBase(store, current, options), IDashboardService
{
    public async Task<ManagerDashboardDto> GetManagerDashboardAsync(CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var reqs = Store.Requests;
            var open = reqs.Where(r => r.IsOpen).ToList();
            var resolved = reqs.Where(r => r.Status == RequestStatus.Approved && r.ResolvedAt is not null).ToList();
            var avg = resolved.Count == 0 ? 0 : resolved.Average(r => (r.ResolvedAt!.Value - r.CreatedAt).TotalHours);

            var statusBreakdown = new[] { RequestStatus.Submitted, RequestStatus.UnderReview, RequestStatus.Assigned, RequestStatus.Accepted, RequestStatus.InProgress, RequestStatus.Completed, RequestStatus.Reopened }
                .Select(s => new ChartPoint(Display.Label(s), reqs.Count(r => r.Status == s), s.ToString())).ToList();
            var categories = Enum.GetValues<MaintenanceCategory>()
                .Select(c => new ChartPoint(Display.Label(c), reqs.Count(r => r.Category == c), c.ToString()))
                .Where(p => p.Value > 0).OrderByDescending(p => p.Value).ToList();

            var activity = reqs.SelectMany(r => r.StatusHistory.Select(h => (r, h)))
                .OrderByDescending(x => x.h.CreatedAt).Take(9)
                .Select(x => new ActivityItemDto(Store.UserById(x.h.ChangedByUserId).FullName, ActivityVerb(x.h.ToStatus),
                    $"{x.r.ReferenceNumber} · {x.r.Title}", x.r.Id, x.h.CreatedAt, x.h.ToStatus.ToString()))
                .ToList();

            var load = Store.Workers.Select(w => w.ToDto(Store))
                .Select(w => new WorkerLoadDto(w.Id, w.FullName, string.Join(", ", w.Specialisations.Select(Display.Label)), w.ActiveJobs, w.MaxConcurrentJobs, w.Availability))
                .OrderByDescending(w => w.Active).ToList();

            return new ManagerDashboardDto(
                Store.Properties.Count, Store.Units.Count, Store.Units.Count(u => u.Status == UnitStatus.Occupied),
                Store.Units.Count(u => u.Status == UnitStatus.Vacant), Store.Tenants.Count(t => Store.ActiveTenancy(t.Id) is not null),
                open.Count, open.Count(r => r.Priority >= Priority.High), reqs.Count(r => r.Status == RequestStatus.Approved),
                reqs.Count(r => r.Status == RequestStatus.Completed), Math.Round(avg, 1),
                reqs.OrderByDescending(r => r.CreatedAt).Take(7).Select(r => r.ToSummary(Store)).ToList(),
                activity, statusBreakdown, categories, load);
        });
    }

    public async Task<TenantDashboardDto> GetTenantDashboardAsync(CancellationToken ct = default)
    {
        RequireRole(UserRole.Tenant);
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var tenant = Store.TenantByUser(Me.Id) ?? throw new NotFoundException("Tenant profile", Me.Id);
            var tenancy = Store.ActiveTenancy(tenant.Id);
            var unit = tenancy is null ? null : Store.Units.First(u => u.Id == tenancy.UnitId);
            var property = unit is null ? null : Store.Properties.First(p => p.Id == unit.PropertyId);
            var mine = Store.Requests.Where(r => r.TenantId == tenant.Id).ToList();
            var updates = mine.SelectMany(r => r.StatusHistory.Select(h => new TimelineEntryDto(h.ToStatus, $"{r.ReferenceNumber} · {DemoMapper.TimelineTitle(h.ToStatus)}", r.Title, Store.UserById(h.ChangedByUserId).FullName, h.CreatedAt)))
                .OrderByDescending(u => u.OccurredAt).Take(5).ToList();
            var now = DateTimeOffset.UtcNow;
            var notices = Store.Notices.Where(n => (n.PropertyId is null || n.PropertyId == property?.Id) && (n.ExpiresAt is null || n.ExpiresAt > now))
                .OrderByDescending(n => n.IsPinned).ThenByDescending(n => n.PublishedAt).Take(3).Select(n => n.ToDto(Store)).ToList();
            return new TenantDashboardDto(property?.Name ?? "No active tenancy", unit?.UnitNumber ?? "—",
                mine.Count(r => r.IsOpen), mine.Count(r => r.Status == RequestStatus.Approved),
                mine.Where(r => r.IsOpen).OrderByDescending(r => r.UpdatedAt).Select(r => r.ToSummary(Store)).ToList(),
                updates, notices, Store.Notifications.Count(n => n.UserId == Me.Id && !n.IsRead));
        });
    }

    public async Task<WorkerDashboardDto> GetWorkerDashboardAsync(CancellationToken ct = default)
    {
        RequireRole(UserRole.Worker);
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var worker = Store.WorkerByUser(Me.Id) ?? throw new NotFoundException("Worker profile", Me.Id);
            var jobs = Store.WorkOrders.Where(o => o.WorkerId == worker.Id && o.Status != WorkOrderStatus.Cancelled).ToList();
            var today = DateTime.Today;
            var monthStart = new DateTimeOffset(new DateTime(today.Year, today.Month, 1));
            var todays = jobs.Where(o => o.IsActive && o.ScheduledFor is { } s && s.LocalDateTime.Date == today)
                .OrderBy(o => o.ScheduledFor).Select(o => o.ToDto(Store)).ToList();
            var needsAction = jobs.Where(o => o.Status == WorkOrderStatus.Pending)
                .OrderByDescending(o => Store.Requests.First(r => r.Id == o.MaintenanceRequestId).Priority).Select(o => o.ToDto(Store)).ToList();
            return new WorkerDashboardDto(Me.FullName, worker.Availability,
                jobs.Count(o => o.IsActive), jobs.Count(o => o.Status == WorkOrderStatus.Pending), jobs.Count(o => o.Status == WorkOrderStatus.InProgress),
                jobs.Count(o => o.CompletedAt >= monthStart), todays, needsAction, Store.Notifications.Count(n => n.UserId == Me.Id && !n.IsRead));
        });
    }

    public async Task<ReportDto> GetReportAsync(DateOnly from, DateOnly to, Guid? propertyId = null, CancellationToken ct = default)
    {
        RequireStaff();
        if (to < from) throw new ValidationFailedException(new Dictionary<string, string[]> { ["To"] = ["The end date must be after the start date."] });
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue));
            var end = new DateTimeOffset(to.ToDateTime(TimeOnly.MaxValue));
            var reqs = Store.Requests.Where(r => r.CreatedAt >= start && r.CreatedAt <= end && (propertyId is null || r.PropertyId == propertyId)).ToList();
            var resolved = reqs.Where(r => r.ResolvedAt is not null).ToList();
            var avg = resolved.Count == 0 ? 0 : resolved.Average(r => (r.ResolvedAt!.Value - r.CreatedAt).TotalHours);
            var responded = reqs.Select(r => (r, first: r.StatusHistory.Where(h => h.ToStatus == RequestStatus.Assigned).OrderBy(h => h.CreatedAt).FirstOrDefault()))
                .Where(x => x.first is not null).ToList();
            var sla = responded.Count == 0 ? 1 : responded.Count(x => (x.first!.CreatedAt - x.r.CreatedAt).TotalHours <= Domain.Workflow.MaintenanceWorkflow.TargetResponseHours(x.r.Priority)) / (double)responded.Count;
            var reopened = reqs.Count(r => r.StatusHistory.Any(h => h.ToStatus == RequestStatus.Reopened));

            var months = new List<ChartPoint>();
            for (var m = new DateTime(from.Year, from.Month, 1); m <= to.ToDateTime(TimeOnly.MinValue); m = m.AddMonths(1))
            {
                var mStart = new DateTimeOffset(m); var mEnd = mStart.AddMonths(1);
                months.Add(new ChartPoint(m.ToString("MMM"), reqs.Count(r => r.CreatedAt >= mStart && r.CreatedAt < mEnd)));
            }
            var byCategory = Enum.GetValues<MaintenanceCategory>().Select(c => new ChartPoint(Display.Label(c), reqs.Count(r => r.Category == c), c.ToString())).Where(p => p.Value > 0).OrderByDescending(p => p.Value).ToList();
            var byPriority = Enum.GetValues<Priority>().Select(p => new ChartPoint(p.ToString(), reqs.Count(r => r.Priority == p), p.ToString())).ToList();
            var byProperty = Store.Properties.Select(p => new ChartPoint(p.Name, reqs.Count(r => r.PropertyId == p.Id), p.Code)).OrderByDescending(p => p.Value).ToList();

            var perf = Store.Workers.Select(w =>
            {
                var orders = Store.WorkOrders.Where(o => o.WorkerId == w.Id && o.CompletedAt is not null && o.CompletedAt >= start && o.CompletedAt <= end).ToList();
                var hours = orders.Where(o => o.ActualHours is not null).Select(o => (double)o.ActualHours!.Value).DefaultIfEmpty(0).Average();
                var reo = orders.Count(o => Store.Requests.First(r => r.Id == o.MaintenanceRequestId).StatusHistory.Any(h => h.ToStatus == RequestStatus.Reopened));
                return new WorkerPerformanceDto(Store.UserById(w.UserId).FullName, orders.Count, Math.Round(hours, 1), w.Rating, reo);
            }).OrderByDescending(p => p.Completed).ToList();

            return new ReportDto(from, to, reqs.Count, resolved.Count, Math.Round(avg, 1), Math.Round(sla, 3),
                reqs.Count == 0 ? 0 : Math.Round(reopened / (double)reqs.Count, 3), months, byCategory, byPriority, byProperty, perf);
        });
    }

    private static string ActivityVerb(RequestStatus s) => s switch
    {
        RequestStatus.Submitted => "submitted",
        RequestStatus.UnderReview => "started reviewing",
        RequestStatus.Assigned => "assigned",
        RequestStatus.Accepted => "accepted",
        RequestStatus.InProgress => "started work on",
        RequestStatus.Completed => "completed",
        RequestStatus.Approved => "approved",
        RequestStatus.Rejected => "declined",
        RequestStatus.Reopened => "reopened",
        _ => "updated"
    };
}
