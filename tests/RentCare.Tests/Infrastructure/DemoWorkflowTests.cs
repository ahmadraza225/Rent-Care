using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;

namespace RentCare.Tests.Infrastructure;

/// <summary>End-to-end maintenance workflow across the three roles using the demo services.</summary>
public class DemoWorkflowTests
{
    [Fact]
    public async Task Full_workflow_from_report_to_approval()
    {
        var h = new DemoHarness();

        // 1–2. Tenant reports a leak → request created with a unique reference
        h.AsTenant();
        var created = await h.Requests.CreateAsync(DemoHarness.LeakRequest());
        Assert.Equal(RequestStatus.Submitted, created.Status);
        Assert.StartsWith("RC-", created.Summary.ReferenceNumber);
        Assert.Single(created.Attachments);

        // 3. Manager is notified (notification + realtime event)
        var manager = h.Store.Users.Single(u => u.Email == "sarah.mitchell@rentcare.demo");
        Assert.Contains(h.Store.Notifications, n => n.UserId == manager.Id && n.MaintenanceRequestId == created.Id);
        Assert.Contains(h.Notifier.Events, e => e.Evt is RequestCreatedEvent);

        // 4–5. Manager reviews and assigns a plumber
        h.AsManager();
        await h.Requests.StartReviewAsync(created.Id);
        var assigned = await h.Requests.AssignAsync(created.Id, new AssignWorkerRequest { WorkerId = h.JamesWorkerId, ScheduledFor = DateTimeOffset.Now.AddDays(1) });
        Assert.Equal(RequestStatus.Assigned, assigned.Status);
        Assert.NotNull(assigned.WorkOrder);
        Assert.Contains(h.Notifier.Events, e => e.Evt is WorkerAssignedEvent);

        // 6–8. Worker receives, accepts, starts
        h.AsWorker();
        var jobs = await h.WorkOrders.GetMyJobsAsync();
        var job = Assert.Single(jobs, j => j.MaintenanceRequestId == created.Id);
        await h.WorkOrders.AcceptAsync(job.Id);
        await h.WorkOrders.StartAsync(job.Id);

        // Completing without an after photo is blocked
        var blocked = await Assert.ThrowsAsync<RentCareException>(() => h.WorkOrders.CompleteAsync(job.Id, new CompleteWorkRequest { Summary = "Replaced the washer and fitting." }));
        Assert.Equal("after_photo_required", blocked.Code);

        // 9–10. Upload photos, add a note, complete
        await h.WorkOrders.UploadPhotosAsync(job.Id, AttachmentKind.BeforePhoto, [DemoHarness.Photo("before.jpg")]);
        await h.WorkOrders.UploadPhotosAsync(job.Id, AttachmentKind.AfterPhoto, [DemoHarness.Photo("after.jpg")]);
        await h.WorkOrders.AddUpdateAsync(job.Id, "Fitting replaced, tested for 15 minutes.");
        var done = await h.WorkOrders.CompleteAsync(job.Id, new CompleteWorkRequest { Summary = "Replaced the washer and fitting.", ActualHours = 1.5m });
        Assert.Equal(WorkOrderStatus.Completed, done.Status);
        Assert.Equal(RequestStatus.Completed, done.RequestStatus);

        // 11–12. Manager approves
        h.AsManager();
        var approved = await h.Requests.ApproveAsync(created.Id, null);
        Assert.Equal(RequestStatus.Approved, approved.Status);
        Assert.Equal(WorkOrderStatus.Closed, approved.WorkOrder!.Status);
        Assert.Equal(7, approved.Timeline.Count);

        // 13. Tenant receives the final notification
        var tenant = h.Store.Users.Single(u => u.Email == "emma.clarke@rentcare.demo");
        Assert.Contains(h.Store.Notifications, n => n.UserId == tenant.Id && n.Type == NotificationType.RequestApproved && n.MaintenanceRequestId == created.Id);
    }

    [Fact]
    public async Task Reopen_returns_request_for_reassignment()
    {
        var h = new DemoHarness();
        h.AsManager();
        var completed = h.Store.Requests.First(r => r.Status == RequestStatus.Completed);
        var reopened = await h.Requests.ReopenAsync(completed.Id, "Leak has returned under the sink.");
        Assert.Equal(RequestStatus.Reopened, reopened.Status);
        Assert.Contains(RequestStatus.Assigned, reopened.AllowedNextStatuses);
        await Assert.ThrowsAsync<ValidationFailedException>(() => h.Requests.ReopenAsync(completed.Id, "no"));
    }

    [Fact]
    public async Task Workers_only_see_their_own_jobs()
    {
        var h = new DemoHarness();
        h.AsWorker();
        var mine = await h.WorkOrders.GetMyJobsAsync(includeClosed: true);
        Assert.NotEmpty(mine);
        Assert.All(mine, j => Assert.Equal(h.JamesWorkerId, j.WorkerId));

        var someoneElses = h.Store.WorkOrders.First(w => w.WorkerId != h.JamesWorkerId);
        await Assert.ThrowsAsync<NotFoundException>(() => h.WorkOrders.GetByIdAsync(someoneElses.Id));

        var visible = await h.Requests.QueryAsync(new MaintenanceQuery { PageSize = 200 });
        var jamesRequestIds = h.Store.WorkOrders.Where(w => w.WorkerId == h.JamesWorkerId).Select(w => w.MaintenanceRequestId).ToHashSet();
        Assert.All(visible.Items, r => Assert.Contains(r.Id, jamesRequestIds));
    }

    [Fact]
    public async Task Tenants_see_only_their_requests_and_cannot_manage()
    {
        var h = new DemoHarness();
        h.AsTenant();
        var mine = await h.Requests.QueryAsync(new MaintenanceQuery { PageSize = 200 });
        Assert.All(mine.Items, r => Assert.Equal("Emma Clarke", r.TenantName));
        await Assert.ThrowsAsync<ForbiddenException>(() => h.Requests.ApproveAsync(mine.Items[0].Id, null));
        await Assert.ThrowsAsync<ForbiddenException>(() => h.Workers.GetAllAsync());
        await Assert.ThrowsAsync<ForbiddenException>(() => h.Dashboard.GetManagerDashboardAsync());
    }

    [Fact]
    public async Task Internal_notes_are_hidden_from_tenants()
    {
        var h = new DemoHarness();
        h.AsManager();
        var req = h.Store.Requests.First(r => r.TenantId == h.Store.Tenants.First(t => h.Store.Users.First(u => u.Id == t.UserId).Email == "emma.clarke@rentcare.demo").Id);
        await h.Requests.AddNoteAsync(req.Id, new AddNoteRequest { Body = "Internal: check invoice", IsInternal = true });
        await h.Requests.AddNoteAsync(req.Id, new AddNoteRequest { Body = "We will visit tomorrow", IsInternal = false });

        h.AsTenant();
        var detail = await h.Requests.GetByIdAsync(req.Id);
        Assert.DoesNotContain(detail.Notes, n => n.IsInternal);
        Assert.Contains(detail.Notes, n => n.Body == "We will visit tomorrow");
        Assert.Null(detail.TenantPhone);
    }

    [Fact]
    public async Task Invalid_transitions_are_rejected_by_services()
    {
        var h = new DemoHarness();
        h.AsManager();
        var submitted = h.Store.Requests.First(r => r.Status == RequestStatus.Submitted);
        var ex = await Assert.ThrowsAsync<RentCareException>(() => h.Requests.ApproveAsync(submitted.Id, null));
        Assert.Equal("invalid_transition", ex.Code);
    }

    [Fact]
    public async Task Off_duty_workers_cannot_be_assigned()
    {
        var h = new DemoHarness();
        h.AsManager();
        var offDuty = h.Store.Workers.First(w => w.Availability == WorkerAvailability.OffDuty);
        var submitted = h.Store.Requests.First(r => r.Status == RequestStatus.Submitted);
        var ex = await Assert.ThrowsAsync<RentCareException>(() => h.Requests.AssignAsync(submitted.Id, new AssignWorkerRequest { WorkerId = offDuty.Id }));
        Assert.Equal("worker_unavailable", ex.Code);
    }

    [Fact]
    public async Task Photo_type_and_count_are_validated()
    {
        var h = new DemoHarness();
        h.AsTenant();
        var bad = DemoHarness.LeakRequest();
        bad.Photos = [new UploadFile("virus.exe", "application/octet-stream", [1, 2, 3])];
        await Assert.ThrowsAsync<ValidationFailedException>(() => h.Requests.CreateAsync(bad));
    }

    [Fact]
    public async Task Manager_dashboard_counts_are_consistent()
    {
        var h = new DemoHarness();
        h.AsManager();
        var d = await h.Dashboard.GetManagerDashboardAsync();
        Assert.Equal(6, d.TotalProperties);
        Assert.Equal(d.TotalUnits, h.Store.Units.Count);
        Assert.True(d.OccupiedUnits + d.VacantUnits <= d.TotalUnits);
        Assert.Equal(h.Store.Requests.Count(r => r.IsOpen), d.OpenRequests);
        Assert.Equal(d.TotalTenants, d.OccupiedUnits);
    }

    [Fact]
    public async Task Demo_login_accepts_seeded_accounts_only_with_correct_password()
    {
        var store = new RentCare.Infrastructure.Demo.DemoDataStore();
        var auth = new RentCare.Infrastructure.Demo.DemoAuthService(store, new() { LatencyMs = 0 });
        await Assert.ThrowsAsync<RentCareException>(() => auth.LoginAsync(new LoginRequest { Email = "sarah.mitchell@rentcare.demo", Password = "wrong-password" }));
        var session = await auth.LoginAsync(new LoginRequest { Email = "sarah.mitchell@rentcare.demo", Password = RentCare.Infrastructure.Demo.DemoDataStore.DemoPassword });
        Assert.Equal(UserRole.Manager, session.User.Role);
        Assert.True(session.IsDemo);
    }

    [Fact]
    public async Task Registration_with_invite_code_creates_tenancy()
    {
        var store = new RentCare.Infrastructure.Demo.DemoDataStore();
        var auth = new RentCare.Infrastructure.Demo.DemoAuthService(store, new() { LatencyMs = 0 });
        var s = await auth.RegisterAsync(new RegisterRequest { FullName = "New Tenant", Email = "new@example.com", InviteCode = "WELCOME24", Password = "secret123", ConfirmPassword = "secret123", AcceptTerms = true });
        Assert.Equal(UserRole.Tenant, s.User.Role);
        var tenant = store.TenantByUser(s.User.Id)!;
        Assert.NotNull(store.ActiveTenancy(tenant.Id));
        await Assert.ThrowsAsync<RentCareException>(() => auth.RegisterAsync(new RegisterRequest { FullName = "Dup", Email = "new@example.com", InviteCode = "WELCOME24", Password = "secret123", ConfirmPassword = "secret123", AcceptTerms = true }));
    }
}
