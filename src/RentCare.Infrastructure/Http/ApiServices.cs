using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Http;

// HTTP implementations of the application interfaces. They call RentCare.Api (see docs/API_CONTRACTS.md).
// Enable with configuration RentCare:DataMode = "Api" and RentCare:ApiBaseUrl = "https://…".

internal static class Q
{
    public static string Build(string path, params (string Key, object? Value)[] args)
    {
        var parts = args.Where(a => a.Value is not null && !(a.Value is string s && string.IsNullOrWhiteSpace(s)))
            .Select(a => $"{a.Key}={Uri.EscapeDataString(a.Value switch
            {
                DateOnly d => d.ToString("yyyy-MM-dd"),
                bool b => b ? "true" : "false",
                _ => a.Value!.ToString()!
            })}");
        var qs = string.Join("&", parts);
        return qs.Length == 0 ? path : $"{path}?{qs}";
    }
}

public sealed class ApiAuthService : IAuthService
{
    private readonly ApiClient _api;
    private readonly ApiSessionStore _sessions;

    public ApiAuthService(ApiClient api, ApiSessionStore sessions)
    {
        _api = api; _sessions = sessions;
        _api.RefreshHandler = RenewAsync;
        _sessions.FreshToken = async () =>
        {
            try { if (Session is { } s && s.ExpiresAt < DateTimeOffset.UtcNow.AddMinutes(1)) await RenewAsync(s.AccessToken); }
            catch (RentCareException) { /* offline: the caller retries later */ }
            return Session?.AccessToken;
        };
    }

    private readonly object _renewLock = new();
    private Task<bool>? _renewing;

    /// <summary>
    /// Renews the session once, however many requests found out at the same time that it has expired: a refresh token works a single time.
    /// Only a refusal by the server signs the user out; a connection problem keeps the session.
    /// </summary>
    private Task<bool> RenewAsync(string refusedToken)
    {
        lock (_renewLock)
        {
            if (Session is null) return Task.FromResult(false);
            if (Session.AccessToken != refusedToken) return Task.FromResult(true); // already renewed
            return _renewing is { IsCompleted: false } running ? running : _renewing = RunAsync();
        }

        async Task<bool> RunAsync()
        {
            await Task.Yield();
            try { await RefreshAsync(); return true; }
            catch (UnauthenticatedException) { Clear(); return false; }
        }
    }

    public AuthSession? Session => _sessions.Session;
    public UserDto? CurrentUser => Session?.User;
    public bool IsAuthenticated => Session is not null;
    public event Action? AuthStateChanged;
    public IReadOnlyList<(string Label, string Email, UserRole Role)> DemoAccounts { get; private set; } = [];

    /// <summary>Called at startup; when the API runs in demo mode it exposes the demo accounts.</summary>
    public async Task LoadDemoAccountsAsync(CancellationToken ct = default)
    {
        try
        {
            var accounts = await _api.GetAsync<List<DemoAccountDto>>("api/auth/demo-accounts", ct);
            DemoAccounts = accounts.Select(a => (a.Label, a.Email, a.Role)).ToList();
        }
        catch (Exception) { DemoAccounts = []; }
        if (DemoAccounts.Count > 0) AuthStateChanged?.Invoke();
    }

    public async Task<AuthSession> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        return Set(await _api.PostPublicAsync<AuthSession>("api/auth/login", request, ct));
    }

    public async Task<AuthSession> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        return Set(await _api.PostPublicAsync<AuthSession>("api/auth/register", request, ct));
    }

    public Task<IReadOnlyList<AvailableHomeDto>> GetAvailableHomesAsync(CancellationToken ct = default) =>
        _api.GetAsync<IReadOnlyList<AvailableHomeDto>>("api/auth/available-homes", ct);

    public Task SendPasswordResetAsync(ForgotPasswordRequest request, CancellationToken ct = default) =>
        _api.PostAsync("api/auth/forgot-password", request, ct);

    public Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default) =>
        _api.PostAsync("api/auth/reset-password", request, ct);

    public async Task<AuthSession> RefreshAsync(CancellationToken ct = default)
    {
        var current = Session ?? throw new UnauthenticatedException();
        return Set(await _api.PostPublicAsync<AuthSession>("api/auth/refresh", new { refreshToken = current.RefreshToken }, ct));
    }

    public async Task<UserDto> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct = default)
    {
        var user = await _api.PutAsync<UserDto>("api/auth/me", request, ct);
        if (Session is { } s) Set(s with { User = user });
        return user;
    }

    public Task LogoutAsync(CancellationToken ct = default)
    {
        var token = Session?.AccessToken;
        Clear(); // signing out never waits for the server
        if (token is not null) _ = RevokeAsync(token);
        return Task.CompletedTask;
    }

    private async Task RevokeAsync(string token)
    {
        try { await _api.PostWithTokenAsync("api/auth/logout", token); }
        catch (Exception) { /* best effort */ }
    }

    private void Clear()
    {
        _sessions.Session = null;
        AuthStateChanged?.Invoke();
    }

    public Task<bool> RestoreAsync(AuthSession session, CancellationToken ct = default)
    {
        if (session.IsDemo && !session.AccessToken.Contains('.')) return Task.FromResult(false); // not a JWT
        Set(session); // an expired token is refreshed automatically on the first 401
        return Task.FromResult(true);
    }

    private AuthSession Set(AuthSession session)
    {
        _sessions.Session = session;
        AuthStateChanged?.Invoke();
        return session;
    }

    public sealed record DemoAccountDto(string Label, string Email, UserRole Role);
}

public sealed class ApiInvitationService(ApiClient api) : IInvitationService
{
    public Task<IReadOnlyList<InvitationDto>> GetAllAsync(CancellationToken ct = default) => api.GetAsync<IReadOnlyList<InvitationDto>>("api/invitations", ct);
    public Task<InvitationDto> CreateAsync(CreateInvitationRequest request, CancellationToken ct = default) => api.PostAsync<InvitationDto>("api/invitations", request, ct);
    public Task RevokeAsync(string code, CancellationToken ct = default) => api.DeleteAsync($"api/invitations/{Uri.EscapeDataString(code)}", ct);
}

public sealed class ApiPropertyService(ApiClient api) : IPropertyService
{
    public Task<IReadOnlyList<PropertyDto>> GetAllAsync(string? search = null, CancellationToken ct = default) =>
        api.GetAsync<IReadOnlyList<PropertyDto>>(Q.Build("api/properties", ("search", search)), ct);
    public Task<PropertyDto> GetByIdAsync(Guid id, CancellationToken ct = default) => api.GetAsync<PropertyDto>($"api/properties/{id}", ct);
    public Task<PropertyDto> CreateAsync(PropertyUpsertRequest request, CancellationToken ct = default) => api.PostAsync<PropertyDto>("api/properties", request, ct);
    public Task<PropertyDto> UpdateAsync(Guid id, PropertyUpsertRequest request, CancellationToken ct = default) => api.PutAsync<PropertyDto>($"api/properties/{id}", request, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => api.DeleteAsync($"api/properties/{id}", ct);
}

public sealed class ApiUnitService(ApiClient api) : IUnitService
{
    public Task<IReadOnlyList<UnitDto>> GetByPropertyAsync(Guid propertyId, CancellationToken ct = default) => api.GetAsync<IReadOnlyList<UnitDto>>($"api/properties/{propertyId}/units", ct);
    public Task<IReadOnlyList<UnitDto>> GetAllAsync(UnitStatus? status = null, CancellationToken ct = default) => api.GetAsync<IReadOnlyList<UnitDto>>(Q.Build("api/units", ("status", status)), ct);
    public Task<UnitDto> GetByIdAsync(Guid id, CancellationToken ct = default) => api.GetAsync<UnitDto>($"api/units/{id}", ct);
    public Task<UnitDto> CreateAsync(UnitUpsertRequest request, CancellationToken ct = default) => api.PostAsync<UnitDto>("api/units", request, ct);
    public Task<UnitDto> UpdateAsync(Guid id, UnitUpsertRequest request, CancellationToken ct = default) => api.PutAsync<UnitDto>($"api/units/{id}", request, ct);
    public Task<IReadOnlyList<TenancyHistoryDto>> GetTenancyHistoryAsync(Guid unitId, CancellationToken ct = default) => api.GetAsync<IReadOnlyList<TenancyHistoryDto>>($"api/units/{unitId}/tenancies", ct);
}

public sealed class ApiTenantService(ApiClient api) : ITenantService
{
    public Task<IReadOnlyList<TenantDto>> GetAllAsync(string? search = null, Guid? propertyId = null, CancellationToken ct = default) =>
        api.GetAsync<IReadOnlyList<TenantDto>>(Q.Build("api/tenants", ("search", search), ("propertyId", propertyId)), ct);
    public Task<TenantDto> GetByIdAsync(Guid id, CancellationToken ct = default) => api.GetAsync<TenantDto>($"api/tenants/{id}", ct);
    public Task<TenantDto> CreateAsync(TenantUpsertRequest request, CancellationToken ct = default) => api.PostAsync<TenantDto>("api/tenants", request, ct);
    public Task<TenantDto> UpdateAsync(Guid id, TenantUpsertRequest request, CancellationToken ct = default) => api.PutAsync<TenantDto>($"api/tenants/{id}", request, ct);
    public Task EndTenancyAsync(Guid tenantId, DateOnly endDate, CancellationToken ct = default) => api.PostAsync($"api/tenants/{tenantId}/end-tenancy", new { endDate }, ct);
    public Task<MyHomeDto> GetMyHomeAsync(CancellationToken ct = default) => api.GetAsync<MyHomeDto>("api/tenants/me/home", ct);
}

public sealed class ApiWorkerService(ApiClient api) : IWorkerService
{
    public Task<IReadOnlyList<WorkerDto>> GetAllAsync(string? search = null, MaintenanceCategory? specialisation = null, CancellationToken ct = default) =>
        api.GetAsync<IReadOnlyList<WorkerDto>>(Q.Build("api/workers", ("search", search), ("specialisation", specialisation)), ct);
    public Task<WorkerDto> GetByIdAsync(Guid id, CancellationToken ct = default) => api.GetAsync<WorkerDto>($"api/workers/{id}", ct);
    public Task<WorkerDto> CreateAsync(WorkerUpsertRequest request, CancellationToken ct = default) => api.PostAsync<WorkerDto>("api/workers", request, ct);
    public Task<WorkerDto> UpdateAsync(Guid id, WorkerUpsertRequest request, CancellationToken ct = default) => api.PutAsync<WorkerDto>($"api/workers/{id}", request, ct);
    public Task SetAvailabilityAsync(Guid id, WorkerAvailability availability, CancellationToken ct = default) => api.PutAsync($"api/workers/{id}/availability", new { availability }, ct);
    public Task<IReadOnlyList<WorkOrderDto>> GetJobsAsync(Guid workerId, bool includeClosed = true, CancellationToken ct = default) =>
        api.GetAsync<IReadOnlyList<WorkOrderDto>>(Q.Build($"api/workers/{workerId}/jobs", ("includeClosed", includeClosed)), ct);
    public Task<IReadOnlyList<WorkerDto>> SuggestForCategoryAsync(MaintenanceCategory category, CancellationToken ct = default) =>
        api.GetAsync<IReadOnlyList<WorkerDto>>(Q.Build("api/workers/suggestions", ("category", category)), ct);
    public Task<WorkerDto> GetMyProfileAsync(CancellationToken ct = default) => api.GetAsync<WorkerDto>("api/workers/me", ct);
}

public sealed class ApiMaintenanceRequestService(ApiClient api) : IMaintenanceRequestService
{
    private const string Base = "api/maintenance";
    public Task<PagedResult<MaintenanceRequestSummaryDto>> QueryAsync(MaintenanceQuery q, CancellationToken ct = default) =>
        api.GetAsync<PagedResult<MaintenanceRequestSummaryDto>>(Q.Build(Base, ("search", q.Search), ("status", q.Status), ("priority", q.Priority),
            ("category", q.Category), ("propertyId", q.PropertyId), ("workerId", q.WorkerId), ("tenantId", q.TenantId),
            ("openOnly", q.OpenOnly ? true : null), ("sortBy", q.SortBy), ("page", q.Page), ("pageSize", q.PageSize)), ct);
    public Task<MaintenanceRequestDetailDto> GetByIdAsync(Guid id, CancellationToken ct = default) => api.GetAsync<MaintenanceRequestDetailDto>($"{Base}/{id}", ct);
    public Task<MaintenanceRequestDetailDto> CreateAsync(CreateMaintenanceRequest request, CancellationToken ct = default) => api.PostAsync<MaintenanceRequestDetailDto>(Base, request, ct);
    public Task<MaintenanceRequestDetailDto> StartReviewAsync(Guid id, CancellationToken ct = default) => api.PostAsync<MaintenanceRequestDetailDto>($"{Base}/{id}/review", null, ct);
    public Task<MaintenanceRequestDetailDto> AssignAsync(Guid id, AssignWorkerRequest request, CancellationToken ct = default) => api.PostAsync<MaintenanceRequestDetailDto>($"{Base}/{id}/assign", request, ct);
    public Task<MaintenanceRequestDetailDto> UpdatePriorityAsync(Guid id, Priority priority, CancellationToken ct = default) => api.PutAsync<MaintenanceRequestDetailDto>($"{Base}/{id}/priority", new { priority }, ct);
    public Task<MaintenanceRequestDetailDto> ApproveAsync(Guid id, string? note, CancellationToken ct = default) => api.PostAsync<MaintenanceRequestDetailDto>($"{Base}/{id}/approve", new { note }, ct);
    public Task<MaintenanceRequestDetailDto> RejectAsync(Guid id, string reason, CancellationToken ct = default) => api.PostAsync<MaintenanceRequestDetailDto>($"{Base}/{id}/reject", new { reason }, ct);
    public Task<MaintenanceRequestDetailDto> ReopenAsync(Guid id, string reason, CancellationToken ct = default) => api.PostAsync<MaintenanceRequestDetailDto>($"{Base}/{id}/reopen", new { reason }, ct);
    public Task<MaintenanceRequestDetailDto> AddNoteAsync(Guid id, AddNoteRequest request, CancellationToken ct = default) => api.PostAsync<MaintenanceRequestDetailDto>($"{Base}/{id}/notes", request, ct);
    public Task<MaintenanceRequestDetailDto> AddPhotosAsync(Guid id, IReadOnlyList<UploadFile> photos, CancellationToken ct = default) => api.PostAsync<MaintenanceRequestDetailDto>($"{Base}/{id}/photos", photos, ct);
    public Task<MaintenanceRequestDetailDto> CancelAsync(Guid id, CancellationToken ct = default) => api.PostAsync<MaintenanceRequestDetailDto>($"{Base}/{id}/cancel", null, ct);
}

public sealed class ApiWorkOrderService(ApiClient api) : IWorkOrderService
{
    private const string Base = "api/work-orders";
    public Task<IReadOnlyList<WorkOrderDto>> GetMyJobsAsync(bool includeClosed = false, CancellationToken ct = default) => api.GetAsync<IReadOnlyList<WorkOrderDto>>(Q.Build($"{Base}/mine", ("includeClosed", includeClosed)), ct);
    public Task<IReadOnlyList<WorkOrderDto>> GetAllAsync(WorkOrderStatus? status = null, CancellationToken ct = default) => api.GetAsync<IReadOnlyList<WorkOrderDto>>(Q.Build(Base, ("status", status)), ct);
    public Task<WorkOrderDto> GetByIdAsync(Guid id, CancellationToken ct = default) => api.GetAsync<WorkOrderDto>($"{Base}/{id}", ct);
    public Task<WorkOrderDto> AcceptAsync(Guid id, CancellationToken ct = default) => api.PostAsync<WorkOrderDto>($"{Base}/{id}/accept", null, ct);
    public Task<WorkOrderDto> DeclineAsync(Guid id, string reason, CancellationToken ct = default) => api.PostAsync<WorkOrderDto>($"{Base}/{id}/decline", new { reason }, ct);
    public Task<WorkOrderDto> StartAsync(Guid id, CancellationToken ct = default) => api.PostAsync<WorkOrderDto>($"{Base}/{id}/start", null, ct);
    public Task<WorkOrderDto> ScheduleAsync(Guid id, ScheduleVisitRequest request, CancellationToken ct = default) => api.PostAsync<WorkOrderDto>($"{Base}/{id}/schedule", request, ct);
    public Task<WorkOrderDto> AddUpdateAsync(Guid id, string message, CancellationToken ct = default) => api.PostAsync<WorkOrderDto>($"{Base}/{id}/updates", new { message }, ct);
    public Task<WorkOrderDto> UploadPhotosAsync(Guid id, AttachmentKind kind, IReadOnlyList<UploadFile> photos, CancellationToken ct = default) =>
        api.PostAsync<WorkOrderDto>(Q.Build($"{Base}/{id}/photos", ("kind", kind)), photos, ct);
    public Task<WorkOrderDto> CompleteAsync(Guid id, CompleteWorkRequest request, CancellationToken ct = default) => api.PostAsync<WorkOrderDto>($"{Base}/{id}/complete", request, ct);
    public Task<IReadOnlyList<ScheduleItemDto>> GetScheduleAsync(DateOnly from, DateOnly to, Guid? workerId = null, CancellationToken ct = default) =>
        api.GetAsync<IReadOnlyList<ScheduleItemDto>>(Q.Build($"{Base}/schedule", ("from", from), ("to", to), ("workerId", workerId)), ct);
}

public sealed class ApiNotificationService : INotificationService, IDisposable
{
    private readonly ApiClient _api;
    private readonly IRealtimeClient _realtime;
    public ApiNotificationService(ApiClient api, IRealtimeClient realtime)
    {
        _api = api; _realtime = realtime;
        _realtime.EventReceived += OnEvent;
    }
    public event Action? NotificationsChanged;
    private void OnEvent(RealtimeEvent e) => NotificationsChanged?.Invoke();
    public Task<IReadOnlyList<NotificationDto>> GetMineAsync(bool unreadOnly = false, CancellationToken ct = default) => _api.GetAsync<IReadOnlyList<NotificationDto>>(Q.Build("api/notifications", ("unreadOnly", unreadOnly)), ct);
    public async Task<int> GetUnreadCountAsync(CancellationToken ct = default) => (await _api.GetAsync<CountDto>("api/notifications/unread-count", ct)).Count;
    public async Task MarkReadAsync(Guid id, CancellationToken ct = default) { await _api.PutAsync($"api/notifications/{id}/read", null, ct); NotificationsChanged?.Invoke(); }
    public async Task MarkAllReadAsync(CancellationToken ct = default) { await _api.PutAsync("api/notifications/read-all", null, ct); NotificationsChanged?.Invoke(); }
    public void Dispose() => _realtime.EventReceived -= OnEvent;
    public sealed record CountDto(int Count);
}

public sealed class ApiNoticeService(ApiClient api) : INoticeService
{
    public Task<IReadOnlyList<NoticeDto>> GetAllAsync(Guid? propertyId = null, CancellationToken ct = default) => api.GetAsync<IReadOnlyList<NoticeDto>>(Q.Build("api/notices", ("propertyId", propertyId)), ct);
    public Task<IReadOnlyList<NoticeDto>> GetForMeAsync(CancellationToken ct = default) => api.GetAsync<IReadOnlyList<NoticeDto>>("api/notices/mine", ct);
    public Task<NoticeDto> CreateAsync(NoticeUpsertRequest request, CancellationToken ct = default) => api.PostAsync<NoticeDto>("api/notices", request, ct);
    public Task<NoticeDto> UpdateAsync(Guid id, NoticeUpsertRequest request, CancellationToken ct = default) => api.PutAsync<NoticeDto>($"api/notices/{id}", request, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => api.DeleteAsync($"api/notices/{id}", ct);
}

public sealed class ApiDocumentService(ApiClient api) : IDocumentService
{
    public Task<IReadOnlyList<DocumentDto>> GetAllAsync(DocumentQuery? query = null, CancellationToken ct = default) =>
        api.GetAsync<IReadOnlyList<DocumentDto>>(Q.Build("api/documents", ("search", query?.Search), ("category", query?.Category), ("propertyId", query?.PropertyId)), ct);
    public Task<DocumentDto> UploadAsync(DocumentUploadRequest request, CancellationToken ct = default) => api.PostAsync<DocumentDto>("api/documents", request, ct);
    public Task SetKnowledgeSourceAsync(Guid id, bool isKnowledgeSource, CancellationToken ct = default) => api.PutAsync($"api/documents/{id}/knowledge-source", new { isKnowledgeSource }, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => api.DeleteAsync($"api/documents/{id}", ct);
}

public sealed class ApiDashboardService(ApiClient api) : IDashboardService
{
    public Task<ManagerDashboardDto> GetManagerDashboardAsync(CancellationToken ct = default) => api.GetAsync<ManagerDashboardDto>("api/dashboard/manager", ct);
    public Task<TenantDashboardDto> GetTenantDashboardAsync(CancellationToken ct = default) => api.GetAsync<TenantDashboardDto>("api/dashboard/tenant", ct);
    public Task<WorkerDashboardDto> GetWorkerDashboardAsync(CancellationToken ct = default) => api.GetAsync<WorkerDashboardDto>("api/dashboard/worker", ct);
    public Task<ReportDto> GetReportAsync(DateOnly from, DateOnly to, Guid? propertyId = null, CancellationToken ct = default) =>
        api.GetAsync<ReportDto>(Q.Build("api/reports", ("from", from), ("to", to), ("propertyId", propertyId)), ct);
}

public sealed class ApiAIService(ApiClient api) : IAIService
{
    public string Mode { get; private set; } = "Server assistant";
    public async Task<AiAnswerDto> AskAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var answer = await api.PostAsync<AiAnswerDto>("api/ai/ask", request, ct);
        Mode = answer.Mode;
        return answer;
    }
    public Task<TriageSuggestionDto> SuggestTriageAsync(string title, string description, CancellationToken ct = default) => api.PostAsync<TriageSuggestionDto>("api/ai/triage", new { title, description }, ct);
    public async Task<string> SummariseRequestAsync(Guid requestId, CancellationToken ct = default) => (await api.GetAsync<SummaryDto>($"api/ai/requests/{requestId}/summary", ct)).Summary;
    public sealed record SummaryDto(string Summary);
}
