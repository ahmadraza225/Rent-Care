using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Domain.Entities;
using RentCare.Domain.Enums;
using RentCare.Domain.Workflow;

namespace RentCare.Infrastructure.Demo;

/// <summary>Entity → DTO projections for the demo store. Call inside <c>lock (store.Sync)</c>.</summary>
internal static class DemoMapper
{
    public static UserDto ToDto(this User u) => new(u.Id, u.Email, u.FullName, u.Phone, u.Role, u.AvatarUrl);

    public static PropertyDto ToDto(this Property p, DemoDataStore s)
    {
        var units = s.Units.Where(u => u.PropertyId == p.Id).ToList();
        var manager = p.ManagerUserId is { } m ? s.Users.FirstOrDefault(u => u.Id == m)?.FullName : null;
        return new PropertyDto(p.Id, p.Name, p.Code, p.AddressLine, p.City, p.PostalCode, p.Type, p.YearBuilt, p.Description,
            units.Count, units.Count(u => u.Status == UnitStatus.Occupied),
            s.Requests.Count(r => r.PropertyId == p.Id && r.IsOpen), manager);
    }

    public static UnitDto ToDto(this Unit u, DemoDataStore s)
    {
        var property = s.Properties.First(p => p.Id == u.PropertyId);
        var tenancy = s.ActiveTenancyForUnit(u.Id);
        var tenant = tenancy is null ? null : s.Tenants.First(t => t.Id == tenancy.TenantId);
        return new UnitDto(u.Id, u.PropertyId, property.Name, u.UnitNumber, u.Floor, u.Bedrooms, u.Bathrooms, u.AreaSqm, u.MonthlyRent,
            u.Status, tenant?.Id, tenant is null ? null : s.UserById(tenant.UserId).FullName, tenancy?.EndDate,
            s.Requests.Count(r => r.UnitId == u.Id && r.IsOpen));
    }

    public static TenantDto ToDto(this Tenant t, DemoDataStore s)
    {
        var user = s.UserById(t.UserId);
        var tenancy = s.ActiveTenancy(t.Id);
        var unit = tenancy is null ? null : s.Units.First(u => u.Id == tenancy.UnitId);
        var property = unit is null ? null : s.Properties.First(p => p.Id == unit.PropertyId);
        var requests = s.Requests.Where(r => r.TenantId == t.Id).ToList();
        return new TenantDto(t.Id, t.UserId, user.FullName, user.Email, user.Phone, property?.Id, property?.Name, unit?.Id, unit?.UnitNumber,
            tenancy?.StartDate, tenancy?.EndDate, tenancy?.MonthlyRent, t.EmergencyContactName, t.EmergencyContactPhone,
            requests.Count(r => r.IsOpen), requests.Count);
    }

    public static WorkerDto ToDto(this Worker w, DemoDataStore s)
    {
        var user = s.UserById(w.UserId);
        var orders = s.WorkOrders.Where(o => o.WorkerId == w.Id).ToList();
        return new WorkerDto(w.Id, w.UserId, user.FullName, user.Email, user.Phone, w.CompanyName, w.Specialisations.ToList(),
            w.Availability, w.HourlyRate, w.Rating, orders.Count(o => o.IsActive),
            orders.Count(o => o.Status is WorkOrderStatus.Completed or WorkOrderStatus.Closed), w.MaxConcurrentJobs);
    }

    public static MaintenanceRequestSummaryDto ToSummary(this MaintenanceRequest r, DemoDataStore s)
    {
        var property = s.Properties.First(p => p.Id == r.PropertyId);
        var unit = s.Units.First(u => u.Id == r.UnitId);
        var tenant = s.Tenants.First(t => t.Id == r.TenantId);
        var wo = s.WorkOrderFor(r.Id);
        var activeWo = wo is { Status: not (WorkOrderStatus.Declined or WorkOrderStatus.Cancelled) } && r.Status != RequestStatus.Reopened ? wo : null;
        var worker = activeWo is null ? null : s.Workers.First(w => w.Id == activeWo.WorkerId);
        return new MaintenanceRequestSummaryDto(r.Id, r.ReferenceNumber, r.Title, r.Category, r.Priority, r.Status,
            property.Id, property.Name, unit.UnitNumber, tenant.Id, s.UserById(tenant.UserId).FullName,
            worker?.Id, worker is null ? null : s.UserById(worker.UserId).FullName,
            r.CreatedAt, r.UpdatedAt ?? r.CreatedAt, activeWo?.ScheduledFor,
            s.Attachments.Count(a => a.MaintenanceRequestId == r.Id && a.Kind == AttachmentKind.IssuePhoto));
    }

    public static AttachmentDto ToDto(this RequestAttachment a, DemoDataStore s) =>
        new(a.Id, a.Kind, a.FileName, a.ContentType, a.SizeBytes, a.Url, s.UserById(a.UploadedByUserId).FullName, a.CreatedAt);

    public static MaintenanceRequestDetailDto ToDetail(this MaintenanceRequest r, DemoDataStore s, UserRole viewerRole)
    {
        var tenant = s.Tenants.First(t => t.Id == r.TenantId);
        var tenantUser = s.UserById(tenant.UserId);
        var property = s.Properties.First(p => p.Id == r.PropertyId);
        var wo = s.WorkOrderFor(r.Id);
        var timeline = r.StatusHistory.OrderBy(h => h.CreatedAt)
            .Select(h => new TimelineEntryDto(h.ToStatus, TimelineTitle(h.ToStatus), h.Note, s.UserById(h.ChangedByUserId).FullName, h.CreatedAt))
            .ToList();
        var isStaff = viewerRole is UserRole.Manager or UserRole.Admin;
        var notes = r.Notes.Where(n => isStaff || !n.IsInternal).OrderBy(n => n.CreatedAt)
            .Select(n => { var a = s.UserById(n.AuthorUserId); return new RequestNoteDto(n.Id, a.FullName, a.Role, n.Body, n.IsInternal, n.CreatedAt); })
            .ToList();
        var attachments = s.Attachments.Where(a => a.MaintenanceRequestId == r.Id).OrderBy(a => a.CreatedAt).Select(a => a.ToDto(s)).ToList();
        return new MaintenanceRequestDetailDto(r.ToSummary(s), r.Description, r.PreferredVisitDate, r.PreferredTimeWindow,
            r.AccessInstructions, r.PermissionToEnter,
            viewerRole == UserRole.Tenant ? null : tenantUser.Phone, viewerRole == UserRole.Tenant ? null : tenantUser.Email,
            property.FullAddressOf(), attachments, timeline, notes, wo?.ToDto(s), MaintenanceWorkflow.NextStatuses(r.Status));
    }

    private static string FullAddressOf(this Property p) => $"{p.AddressLine}, {p.City} {p.PostalCode}";

    public static string TimelineTitle(RequestStatus s) => s switch
    {
        RequestStatus.Submitted => "Request submitted",
        RequestStatus.UnderReview => "Under review by manager",
        RequestStatus.Assigned => "Technician assigned",
        RequestStatus.Accepted => "Job accepted",
        RequestStatus.InProgress => "Work in progress",
        RequestStatus.Completed => "Repair completed",
        RequestStatus.Approved => "Approved & closed",
        RequestStatus.Rejected => "Request declined",
        RequestStatus.Reopened => "Request reopened",
        _ => Display.Label(s)
    };

    public static WorkOrderDto ToDto(this WorkOrder w, DemoDataStore s)
    {
        var r = s.Requests.First(x => x.Id == w.MaintenanceRequestId);
        var property = s.Properties.First(p => p.Id == r.PropertyId);
        var unit = s.Units.First(u => u.Id == r.UnitId);
        var tenantUser = s.UserById(s.Tenants.First(t => t.Id == r.TenantId).UserId);
        var worker = s.Workers.First(x => x.Id == w.WorkerId);
        var updates = w.Updates.OrderByDescending(u => u.CreatedAt)
            .Select(u => new WorkUpdateDto(u.Id, u.Type, u.Message, s.UserById(u.AuthorUserId).FullName, u.CreatedAt, u.NewStatus)).ToList();
        var photos = s.Attachments.Where(a => a.MaintenanceRequestId == r.Id && a.Kind != AttachmentKind.Document)
            .OrderBy(a => a.CreatedAt).Select(a => a.ToDto(s)).ToList();
        return new WorkOrderDto(w.Id, r.Id, r.ReferenceNumber, r.Title, r.Description, r.Category, r.Priority, r.Status, w.Status,
            worker.Id, s.UserById(worker.UserId).FullName, property.Name, property.FullAddressOf(), unit.UnitNumber,
            tenantUser.FullName, tenantUser.Phone, r.AccessInstructions, r.PermissionToEnter,
            w.CreatedAt, w.ScheduledFor, w.AcceptedAt, w.StartedAt, w.CompletedAt, w.EstimatedHours, w.ActualHours,
            w.ManagerInstructions, w.CompletionSummary, updates, photos);
    }

    public static NotificationDto ToDto(this Notification n) =>
        new(n.Id, n.Type, n.Title, n.Message, n.MaintenanceRequestId, n.IsRead, n.CreatedAt);

    public static NoticeDto ToDto(this PropertyNotice n, DemoDataStore s) =>
        new(n.Id, n.PropertyId, n.PropertyId is { } pid ? s.Properties.First(p => p.Id == pid).Name : "All properties",
            n.Title, n.Body, n.Category, n.IsPinned, n.PublishedAt, n.ExpiresAt, s.UserById(n.AuthorUserId).FullName);

    public static DocumentDto ToDto(this Document d, DemoDataStore s) =>
        new(d.Id, d.Title, d.Category, d.Visibility, d.FileName, d.ContentType, d.SizeBytes, d.PropertyId,
            d.PropertyId is { } pid ? s.Properties.First(p => p.Id == pid).Name : null, d.IsKnowledgeSource, d.CreatedAt,
            s.UserById(d.UploadedByUserId).FullName, d.Url);
}
