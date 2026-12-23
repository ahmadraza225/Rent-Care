using Microsoft.AspNetCore.Mvc;
using RentCare.Api.Auth;
using RentCare.Api.Supabase;
using static RentCare.Api.Supabase.SupabaseSetup;
using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.Demo;

namespace RentCare.Api.Endpoints;

// Minimal-API endpoint map. Each endpoint is a thin adapter over an Application interface; business rules and
// row-level authorisation live in the service implementations. Contracts: docs/API_CONTRACTS.md.

public static class EndpointMap
{
    public sealed record ReasonBody(string Reason);
    public sealed record NoteBody(string? Note);
    public sealed record PriorityBody(Priority Priority);
    public sealed record MessageBody(string Message);
    public sealed record AvailabilityBody(WorkerAvailability Availability);
    public sealed record EndTenancyBody(DateOnly EndDate);
    public sealed record KnowledgeBody(bool IsKnowledgeSource);
    public sealed record TriageBody(string Title, string Description);
    public sealed record RefreshBody(string RefreshToken);

    public static WebApplication MapRentCareEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").AddEndpointFilter(SupabaseSetup.CommitFilter);

        // ───────────── Auth ─────────────
        var auth = api.MapGroup("/auth").WithTags("Auth");
        auth.MapGet("/demo-accounts", (IConfiguration config) =>
            !string.Equals(config["RentCare:DataMode"] ?? "Demo", "Demo", StringComparison.OrdinalIgnoreCase)
                ? Results.Ok(Array.Empty<object>())
                : Results.Ok(new[]
                {
                    new { label = "Property manager", email = DemoDataStore.ManagerEmail, role = UserRole.Manager },
                    new { label = "Tenant", email = DemoDataStore.TenantEmail, role = UserRole.Tenant },
                    new { label = "Maintenance worker", email = DemoDataStore.WorkerEmail, role = UserRole.Worker },
                })).WithMetadata(new SupabaseSetup.NoDataTransaction());
        // These talk to the auth provider; registration manages its own transaction
        var noTx = new SupabaseSetup.NoDataTransaction();
        auth.MapPost("/login", (LoginRequest req, IAuthBackend backend, CancellationToken ct) => { ModelValidator.EnsureValid(req); return backend.LoginAsync(req, ct); }).WithMetadata(noTx);
        auth.MapPost("/register", (RegisterRequest req, IAuthBackend backend, CancellationToken ct) => { ModelValidator.EnsureValid(req); return backend.RegisterAsync(req, ct); }).WithMetadata(noTx);
        auth.MapGet("/available-homes", (DemoDataStore store) => { lock (store.Sync) return store.AvailableHomes(); });
        auth.MapPost("/refresh", (RefreshBody body, IAuthBackend backend, CancellationToken ct) => backend.RefreshAsync(body.RefreshToken, ct)).WithMetadata(noTx);
        auth.MapPost("/forgot-password", async (ForgotPasswordRequest req, IAuthBackend backend, CancellationToken ct) =>
        {
            ModelValidator.EnsureValid(req);
            await backend.ForgotPasswordAsync(req.Email, ct);
            return Results.Accepted();
        }).WithMetadata(noTx);
        auth.MapPost("/reset-password", async (ResetPasswordRequest req, IAuthBackend backend, CancellationToken ct) =>
        {
            ModelValidator.EnsureValid(req);
            await backend.ResetPasswordAsync(req, ct);
            return Results.NoContent();
        }).WithMetadata(noTx);
        auth.MapPost("/logout", async (HttpContext http, IAuthBackend backend, CancellationToken ct) =>
        {
            var header = http.Request.Headers.Authorization.ToString();
            await backend.LogoutAsync(header.StartsWith("Bearer ") ? header[7..] : null, ct);
            return Results.NoContent();
        }).RequireAuthorization().WithMetadata(noTx);
        auth.MapGet("/me", (ICurrentUserContext me) => me.User is { } u ? Results.Ok(u) : Results.Unauthorized()).RequireAuthorization();
        auth.MapPut("/me", (UpdateProfileRequest req, ICurrentUserContext me, DemoDataStore store) =>
        {
            ModelValidator.EnsureValid(req);
            var current = me.User ?? throw new UnauthenticatedException();
            lock (store.Sync)
            {
                var u = store.UserById(current.Id);
                u.FullName = req.FullName.Trim(); u.Phone = req.Phone; u.Touch();
                return new UserDto(u.Id, u.Email, u.FullName, u.Phone, u.Role);
            }
        }).RequireAuthorization();

        var invitations = api.MapGroup("/invitations").WithTags("Invitations").RequireAuthorization(RentCareClaims.StaffPolicy);
        invitations.MapGet("/", (IInvitationService s, CancellationToken ct) => s.GetAllAsync(ct));
        invitations.MapPost("/", (CreateInvitationRequest r, IInvitationService s, CancellationToken ct) => s.CreateAsync(r, ct));
        invitations.MapDelete("/{code}", async (string code, IInvitationService s, CancellationToken ct) => { await s.RevokeAsync(code, ct); return Results.NoContent(); });

        // ───────────── Properties & units ─────────────
        var props = api.MapGroup("/properties").WithTags("Properties").RequireAuthorization();
        props.MapGet("/", (string? search, IPropertyService s, CancellationToken ct) => s.GetAllAsync(search, ct));
        props.MapGet("/{id:guid}", (Guid id, IPropertyService s, CancellationToken ct) => s.GetByIdAsync(id, ct));
        props.MapPost("/", async (PropertyUpsertRequest r, IPropertyService s, CancellationToken ct) => { var p = await s.CreateAsync(r, ct); return Results.Created($"/api/properties/{p.Id}", p); }).RequireAuthorization(RentCareClaims.StaffPolicy);
        props.MapPut("/{id:guid}", (Guid id, PropertyUpsertRequest r, IPropertyService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        props.MapDelete("/{id:guid}", async (Guid id, IPropertyService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).RequireAuthorization(RentCareClaims.StaffPolicy);
        props.MapGet("/{id:guid}/units", (Guid id, IUnitService s, CancellationToken ct) => s.GetByPropertyAsync(id, ct));

        var units = api.MapGroup("/units").WithTags("Units").RequireAuthorization(RentCareClaims.StaffPolicy);
        units.MapGet("/", (UnitStatus? status, IUnitService s, CancellationToken ct) => s.GetAllAsync(status, ct));
        units.MapGet("/{id:guid}", (Guid id, IUnitService s, CancellationToken ct) => s.GetByIdAsync(id, ct));
        units.MapPost("/", async (UnitUpsertRequest r, IUnitService s, CancellationToken ct) => { var u = await s.CreateAsync(r, ct); return Results.Created($"/api/units/{u.Id}", u); });
        units.MapPut("/{id:guid}", (Guid id, UnitUpsertRequest r, IUnitService s, CancellationToken ct) => s.UpdateAsync(id, r, ct));
        units.MapGet("/{id:guid}/tenancies", (Guid id, IUnitService s, CancellationToken ct) => s.GetTenancyHistoryAsync(id, ct));

        // ───────────── Tenants ─────────────
        var tenants = api.MapGroup("/tenants").WithTags("Tenants").RequireAuthorization();
        tenants.MapGet("/me/home", (ITenantService s, CancellationToken ct) => s.GetMyHomeAsync(ct)).RequireAuthorization(RentCareClaims.TenantPolicy);
        tenants.MapGet("/", (string? search, Guid? propertyId, ITenantService s, CancellationToken ct) => s.GetAllAsync(search, propertyId, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        tenants.MapGet("/{id:guid}", (Guid id, ITenantService s, CancellationToken ct) => s.GetByIdAsync(id, ct));
        tenants.MapPost("/", async (TenantUpsertRequest r, ITenantService s, CancellationToken ct) => { var t = await s.CreateAsync(r, ct); return Results.Created($"/api/tenants/{t.Id}", t); }).RequireAuthorization(RentCareClaims.StaffPolicy);
        tenants.MapPut("/{id:guid}", (Guid id, TenantUpsertRequest r, ITenantService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        tenants.MapPost("/{id:guid}/end-tenancy", async (Guid id, EndTenancyBody b, ITenantService s, CancellationToken ct) => { await s.EndTenancyAsync(id, b.EndDate, ct); return Results.NoContent(); }).RequireAuthorization(RentCareClaims.StaffPolicy);

        // ───────────── Workers ─────────────
        var workers = api.MapGroup("/workers").WithTags("Workers").RequireAuthorization();
        workers.MapGet("/me", (IWorkerService s, CancellationToken ct) => s.GetMyProfileAsync(ct)).RequireAuthorization(RentCareClaims.WorkerPolicy);
        workers.MapGet("/", (string? search, MaintenanceCategory? specialisation, IWorkerService s, CancellationToken ct) => s.GetAllAsync(search, specialisation, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        workers.MapGet("/suggestions", (MaintenanceCategory category, IWorkerService s, CancellationToken ct) => s.SuggestForCategoryAsync(category, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        workers.MapGet("/{id:guid}", (Guid id, IWorkerService s, CancellationToken ct) => s.GetByIdAsync(id, ct));
        workers.MapPost("/", async (WorkerUpsertRequest r, IWorkerService s, CancellationToken ct) => { var w = await s.CreateAsync(r, ct); return Results.Created($"/api/workers/{w.Id}", w); }).RequireAuthorization(RentCareClaims.StaffPolicy);
        workers.MapPut("/{id:guid}", (Guid id, WorkerUpsertRequest r, IWorkerService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        workers.MapPut("/{id:guid}/availability", async (Guid id, AvailabilityBody b, IWorkerService s, CancellationToken ct) => { await s.SetAvailabilityAsync(id, b.Availability, ct); return Results.NoContent(); });
        workers.MapGet("/{id:guid}/jobs", (Guid id, bool? includeClosed, IWorkerService s, CancellationToken ct) => s.GetJobsAsync(id, includeClosed ?? true, ct));

        // ───────────── Maintenance requests ─────────────
        var m = api.MapGroup("/maintenance").WithTags("Maintenance").RequireAuthorization();
        m.MapGet("/", ([AsParameters] MaintenanceQueryParams p, IMaintenanceRequestService s, CancellationToken ct) => s.QueryAsync(p.ToQuery(), ct));
        m.MapGet("/{id:guid}", (Guid id, IMaintenanceRequestService s, CancellationToken ct) => s.GetByIdAsync(id, ct));
        m.MapPost("/", async (CreateMaintenanceRequest r, IMaintenanceRequestService s, CancellationToken ct) => { var d = await s.CreateAsync(r, ct); return Results.Created($"/api/maintenance/{d.Id}", d); }).RequireAuthorization(RentCareClaims.TenantPolicy);
        m.MapPut("/{id:guid}", (Guid id, PriorityBody b, IMaintenanceRequestService s, CancellationToken ct) => s.UpdatePriorityAsync(id, b.Priority, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        m.MapPut("/{id:guid}/priority", (Guid id, PriorityBody b, IMaintenanceRequestService s, CancellationToken ct) => s.UpdatePriorityAsync(id, b.Priority, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        m.MapPost("/{id:guid}/review", (Guid id, IMaintenanceRequestService s, CancellationToken ct) => s.StartReviewAsync(id, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        m.MapPost("/{id:guid}/assign", (Guid id, AssignWorkerRequest r, IMaintenanceRequestService s, CancellationToken ct) => s.AssignAsync(id, r, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        m.MapPost("/{id:guid}/approve", (Guid id, NoteBody b, IMaintenanceRequestService s, CancellationToken ct) => s.ApproveAsync(id, b.Note, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        m.MapPost("/{id:guid}/reject", (Guid id, ReasonBody b, IMaintenanceRequestService s, CancellationToken ct) => s.RejectAsync(id, b.Reason, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        m.MapPost("/{id:guid}/reopen", (Guid id, ReasonBody b, IMaintenanceRequestService s, CancellationToken ct) => s.ReopenAsync(id, b.Reason, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        m.MapPost("/{id:guid}/notes", (Guid id, AddNoteRequest r, IMaintenanceRequestService s, CancellationToken ct) => s.AddNoteAsync(id, r, ct));
        m.MapPost("/{id:guid}/photos", (Guid id, List<UploadFile> photos, IMaintenanceRequestService s, CancellationToken ct) => s.AddPhotosAsync(id, photos, ct));
        m.MapPost("/{id:guid}/cancel", (Guid id, IMaintenanceRequestService s, CancellationToken ct) => s.CancelAsync(id, ct)).RequireAuthorization(RentCareClaims.TenantPolicy);
        // Convenience alias: worker completes the active work order of a request
        m.MapPost("/{id:guid}/complete", async (Guid id, CompleteWorkRequest r, IMaintenanceRequestService req, IWorkOrderService wo, CancellationToken ct) =>
        {
            var detail = await req.GetByIdAsync(id, ct);
            var workOrder = detail.WorkOrder ?? throw new RentCareException("This request has no work order.", "no_work_order", 409);
            return await wo.CompleteAsync(workOrder.Id, r, ct);
        }).RequireAuthorization(RentCareClaims.WorkerPolicy);

        // ───────────── Work orders ─────────────
        var w = api.MapGroup("/work-orders").WithTags("Work orders").RequireAuthorization();
        w.MapGet("/mine", (bool? includeClosed, IWorkOrderService s, CancellationToken ct) => s.GetMyJobsAsync(includeClosed ?? false, ct)).RequireAuthorization(RentCareClaims.WorkerPolicy);
        w.MapGet("/schedule", (DateOnly from, DateOnly to, Guid? workerId, IWorkOrderService s, CancellationToken ct) => s.GetScheduleAsync(from, to, workerId, ct));
        w.MapGet("/", (WorkOrderStatus? status, IWorkOrderService s, CancellationToken ct) => s.GetAllAsync(status, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        w.MapGet("/{id:guid}", (Guid id, IWorkOrderService s, CancellationToken ct) => s.GetByIdAsync(id, ct));
        w.MapPost("/{id:guid}/accept", (Guid id, IWorkOrderService s, CancellationToken ct) => s.AcceptAsync(id, ct)).RequireAuthorization(RentCareClaims.WorkerPolicy);
        w.MapPost("/{id:guid}/decline", (Guid id, ReasonBody b, IWorkOrderService s, CancellationToken ct) => s.DeclineAsync(id, b.Reason, ct)).RequireAuthorization(RentCareClaims.WorkerPolicy);
        w.MapPost("/{id:guid}/start", (Guid id, IWorkOrderService s, CancellationToken ct) => s.StartAsync(id, ct)).RequireAuthorization(RentCareClaims.WorkerPolicy);
        w.MapPost("/{id:guid}/schedule", (Guid id, ScheduleVisitRequest r, IWorkOrderService s, CancellationToken ct) => s.ScheduleAsync(id, r, ct));
        w.MapPost("/{id:guid}/updates", (Guid id, MessageBody b, IWorkOrderService s, CancellationToken ct) => s.AddUpdateAsync(id, b.Message, ct)).RequireAuthorization(RentCareClaims.WorkerPolicy);
        w.MapPost("/{id:guid}/photos", (Guid id, AttachmentKind kind, List<UploadFile> photos, IWorkOrderService s, CancellationToken ct) => s.UploadPhotosAsync(id, kind, photos, ct)).RequireAuthorization(RentCareClaims.WorkerPolicy);
        w.MapPost("/{id:guid}/complete", (Guid id, CompleteWorkRequest r, IWorkOrderService s, CancellationToken ct) => s.CompleteAsync(id, r, ct)).RequireAuthorization(RentCareClaims.WorkerPolicy);

        // ───────────── Notifications, notices, documents ─────────────
        var n = api.MapGroup("/notifications").WithTags("Notifications").RequireAuthorization();
        n.MapGet("/", (bool? unreadOnly, INotificationService s, CancellationToken ct) => s.GetMineAsync(unreadOnly ?? false, ct));
        n.MapGet("/unread-count", async (INotificationService s, CancellationToken ct) => new { count = await s.GetUnreadCountAsync(ct) });
        n.MapPut("/{id:guid}/read", async (Guid id, INotificationService s, CancellationToken ct) => { await s.MarkReadAsync(id, ct); return Results.NoContent(); });
        n.MapPut("/read-all", async (INotificationService s, CancellationToken ct) => { await s.MarkAllReadAsync(ct); return Results.NoContent(); });

        var notices = api.MapGroup("/notices").WithTags("Announcements").RequireAuthorization();
        notices.MapGet("/", (Guid? propertyId, INoticeService s, CancellationToken ct) => s.GetAllAsync(propertyId, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        notices.MapGet("/mine", (INoticeService s, CancellationToken ct) => s.GetForMeAsync(ct));
        notices.MapPost("/", async (NoticeUpsertRequest r, INoticeService s, CancellationToken ct) => { var x = await s.CreateAsync(r, ct); return Results.Created($"/api/notices/{x.Id}", x); }).RequireAuthorization(RentCareClaims.StaffPolicy);
        notices.MapPut("/{id:guid}", (Guid id, NoticeUpsertRequest r, INoticeService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        notices.MapDelete("/{id:guid}", async (Guid id, INoticeService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).RequireAuthorization(RentCareClaims.StaffPolicy);

        var docs = api.MapGroup("/documents").WithTags("Documents").RequireAuthorization();
        docs.MapGet("/", (string? search, DocumentCategory? category, Guid? propertyId, IDocumentService s, CancellationToken ct) =>
            s.GetAllAsync(new DocumentQuery { Search = search, Category = category, PropertyId = propertyId }, ct));
        docs.MapPost("/", async (DocumentUploadRequest r, IDocumentService s, CancellationToken ct) => { var d = await s.UploadAsync(r, ct); return Results.Created($"/api/documents/{d.Id}", d); }).RequireAuthorization(RentCareClaims.StaffPolicy);
        docs.MapPut("/{id:guid}/knowledge-source", async (Guid id, KnowledgeBody b, IDocumentService s, CancellationToken ct) => { await s.SetKnowledgeSourceAsync(id, b.IsKnowledgeSource, ct); return Results.NoContent(); }).RequireAuthorization(RentCareClaims.StaffPolicy);
        docs.MapDelete("/{id:guid}", async (Guid id, IDocumentService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).RequireAuthorization(RentCareClaims.StaffPolicy);

        // ───────────── Dashboards, reports, AI ─────────────
        var dash = api.MapGroup("/dashboard").WithTags("Dashboard").RequireAuthorization();
        dash.MapGet("/manager", (IDashboardService s, CancellationToken ct) => s.GetManagerDashboardAsync(ct)).RequireAuthorization(RentCareClaims.StaffPolicy);
        dash.MapGet("/tenant", (IDashboardService s, CancellationToken ct) => s.GetTenantDashboardAsync(ct)).RequireAuthorization(RentCareClaims.TenantPolicy);
        dash.MapGet("/worker", (IDashboardService s, CancellationToken ct) => s.GetWorkerDashboardAsync(ct)).RequireAuthorization(RentCareClaims.WorkerPolicy);
        api.MapGet("/reports", (DateOnly from, DateOnly to, Guid? propertyId, IDashboardService s, CancellationToken ct) => s.GetReportAsync(from, to, propertyId, ct))
            .WithTags("Reports").RequireAuthorization(RentCareClaims.StaffPolicy);

        var ai = api.MapGroup("/ai").WithTags("AI assistant").RequireAuthorization();
        ai.MapGet("/mode", (IAIService s) => new { mode = s.Mode });
        ai.MapPost("/ask", (AiChatRequest r, IAIService s, CancellationToken ct) => { ModelValidator.EnsureValid(r); return s.AskAsync(r, ct); }).WithMetadata(new ReadOnlyPost());
        ai.MapPost("/triage", (TriageBody b, IAIService s, CancellationToken ct) => s.SuggestTriageAsync(b.Title, b.Description, ct)).WithMetadata(new ReadOnlyPost());
        ai.MapGet("/requests/{id:guid}/summary", async (Guid id, IAIService s, CancellationToken ct) => new { summary = await s.SummariseRequestAsync(id, ct) }).RequireAuthorization(RentCareClaims.StaffPolicy);

        return app;
    }

    public sealed class MaintenanceQueryParams
    {
        public string? Search { get; set; }
        public RequestStatus? Status { get; set; }
        public Priority? Priority { get; set; }
        public MaintenanceCategory? Category { get; set; }
        public Guid? PropertyId { get; set; }
        public Guid? WorkerId { get; set; }
        public Guid? TenantId { get; set; }
        public bool? OpenOnly { get; set; }
        public string? SortBy { get; set; }
        public int? Page { get; set; }
        public int? PageSize { get; set; }

        public MaintenanceQuery ToQuery() => new()
        {
            Search = Search, Status = Status, Priority = Priority, Category = Category, PropertyId = PropertyId, WorkerId = WorkerId,
            TenantId = TenantId, OpenOnly = OpenOnly ?? false, SortBy = SortBy ?? "newest", Page = Page ?? 1, PageSize = PageSize ?? 25
        };
    }
}
