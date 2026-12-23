using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Domain.Enums;

namespace RentCare.Application.Interfaces;

// Every UI component talks to the backend exclusively through these interfaces.
// Implementations:
//   • RentCare.Infrastructure.Demo.*      — in-memory demo data (default, no backend needed)
//   • RentCare.Infrastructure.Http.*      — calls RentCare.Api over HTTP (set RentCare:DataMode = "Api")
//   • (Ahmed) EF Core / Supabase-backed implementations used by RentCare.Api

public interface IAuthService
{
    AuthSession? Session { get; }
    UserDto? CurrentUser { get; }
    bool IsAuthenticated { get; }
    event Action? AuthStateChanged;

    Task<AuthSession> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<AuthSession> RegisterAsync(RegisterRequest request, CancellationToken ct = default);
    /// <summary>Vacant homes a new tenant can choose. Available without signing in.</summary>
    Task<IReadOnlyList<AvailableHomeDto>> GetAvailableHomesAsync(CancellationToken ct = default);
    Task SendPasswordResetAsync(ForgotPasswordRequest request, CancellationToken ct = default);
    /// <summary>Completes the "forgot password" flow.</summary>
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default);
    Task<AuthSession> RefreshAsync(CancellationToken ct = default);
    Task<UserDto> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct = default);
    Task LogoutAsync(CancellationToken ct = default);
    /// <summary>Restores a session previously persisted by the host (browser sessionStorage / MAUI SecureStorage).</summary>
    Task<bool> RestoreAsync(AuthSession session, CancellationToken ct = default);
    /// <summary>Demo accounts shown on the login screen (empty when connected to a real backend).</summary>
    IReadOnlyList<(string Label, string Email, UserRole Role)> DemoAccounts { get; }
}

/// <summary>Single-use codes that managers give to new tenants, workers and managers.</summary>
public interface IInvitationService
{
    Task<IReadOnlyList<InvitationDto>> GetAllAsync(CancellationToken ct = default);
    Task<InvitationDto> CreateAsync(CreateInvitationRequest request, CancellationToken ct = default);
    Task RevokeAsync(string code, CancellationToken ct = default);
}

/// <summary>Who is calling. On clients it is backed by IAuthService; on the API by the JWT claims.</summary>
public interface ICurrentUserContext
{
    UserDto? User { get; }
}

public interface IPropertyService
{
    Task<IReadOnlyList<PropertyDto>> GetAllAsync(string? search = null, CancellationToken ct = default);
    Task<PropertyDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<PropertyDto> CreateAsync(PropertyUpsertRequest request, CancellationToken ct = default);
    Task<PropertyDto> UpdateAsync(Guid id, PropertyUpsertRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IUnitService
{
    Task<IReadOnlyList<UnitDto>> GetByPropertyAsync(Guid propertyId, CancellationToken ct = default);
    Task<IReadOnlyList<UnitDto>> GetAllAsync(UnitStatus? status = null, CancellationToken ct = default);
    Task<UnitDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<UnitDto> CreateAsync(UnitUpsertRequest request, CancellationToken ct = default);
    Task<UnitDto> UpdateAsync(Guid id, UnitUpsertRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<TenancyHistoryDto>> GetTenancyHistoryAsync(Guid unitId, CancellationToken ct = default);
}

public interface ITenantService
{
    Task<IReadOnlyList<TenantDto>> GetAllAsync(string? search = null, Guid? propertyId = null, CancellationToken ct = default);
    Task<TenantDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<TenantDto> CreateAsync(TenantUpsertRequest request, CancellationToken ct = default);
    Task<TenantDto> UpdateAsync(Guid id, TenantUpsertRequest request, CancellationToken ct = default);
    Task EndTenancyAsync(Guid tenantId, DateOnly endDate, CancellationToken ct = default);
    /// <summary>The signed-in tenant's home (property, unit, manager contacts).</summary>
    Task<MyHomeDto> GetMyHomeAsync(CancellationToken ct = default);
}

public interface IWorkerService
{
    Task<IReadOnlyList<WorkerDto>> GetAllAsync(string? search = null, MaintenanceCategory? specialisation = null, CancellationToken ct = default);
    Task<WorkerDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<WorkerDto> CreateAsync(WorkerUpsertRequest request, CancellationToken ct = default);
    Task<WorkerDto> UpdateAsync(Guid id, WorkerUpsertRequest request, CancellationToken ct = default);
    Task SetAvailabilityAsync(Guid id, WorkerAvailability availability, CancellationToken ct = default);
    Task<IReadOnlyList<WorkOrderDto>> GetJobsAsync(Guid workerId, bool includeClosed = true, CancellationToken ct = default);
    /// <summary>Workers ranked for a request (specialisation match, availability, current load).</summary>
    Task<IReadOnlyList<WorkerDto>> SuggestForCategoryAsync(MaintenanceCategory category, CancellationToken ct = default);
    Task<WorkerDto> GetMyProfileAsync(CancellationToken ct = default);
}

public interface IMaintenanceRequestService
{
    /// <summary>Managers see everything; tenants only their own requests; workers only requests assigned to them.</summary>
    Task<PagedResult<MaintenanceRequestSummaryDto>> QueryAsync(MaintenanceQuery query, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> CreateAsync(CreateMaintenanceRequest request, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> StartReviewAsync(Guid id, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> AssignAsync(Guid id, AssignWorkerRequest request, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> UpdatePriorityAsync(Guid id, Priority priority, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> ApproveAsync(Guid id, string? note, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> RejectAsync(Guid id, string reason, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> ReopenAsync(Guid id, string reason, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> AddNoteAsync(Guid id, AddNoteRequest request, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> AddPhotosAsync(Guid id, IReadOnlyList<UploadFile> photos, CancellationToken ct = default);
    Task<MaintenanceRequestDetailDto> CancelAsync(Guid id, CancellationToken ct = default);
}

public interface IWorkOrderService
{
    /// <summary>Jobs assigned to the signed-in worker only.</summary>
    Task<IReadOnlyList<WorkOrderDto>> GetMyJobsAsync(bool includeClosed = false, CancellationToken ct = default);
    Task<IReadOnlyList<WorkOrderDto>> GetAllAsync(WorkOrderStatus? status = null, CancellationToken ct = default);
    Task<WorkOrderDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<WorkOrderDto> AcceptAsync(Guid id, CancellationToken ct = default);
    Task<WorkOrderDto> DeclineAsync(Guid id, string reason, CancellationToken ct = default);
    Task<WorkOrderDto> StartAsync(Guid id, CancellationToken ct = default);
    Task<WorkOrderDto> ScheduleAsync(Guid id, ScheduleVisitRequest request, CancellationToken ct = default);
    Task<WorkOrderDto> AddUpdateAsync(Guid id, string message, CancellationToken ct = default);
    Task<WorkOrderDto> UploadPhotosAsync(Guid id, AttachmentKind kind, IReadOnlyList<UploadFile> photos, CancellationToken ct = default);
    Task<WorkOrderDto> CompleteAsync(Guid id, CompleteWorkRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<ScheduleItemDto>> GetScheduleAsync(DateOnly from, DateOnly to, Guid? workerId = null, CancellationToken ct = default);
}

public interface INotificationService
{
    event Action? NotificationsChanged;
    Task<IReadOnlyList<NotificationDto>> GetMineAsync(bool unreadOnly = false, CancellationToken ct = default);
    Task<int> GetUnreadCountAsync(CancellationToken ct = default);
    Task MarkReadAsync(Guid id, CancellationToken ct = default);
    Task MarkAllReadAsync(CancellationToken ct = default);
}

public interface INoticeService
{
    Task<IReadOnlyList<NoticeDto>> GetAllAsync(Guid? propertyId = null, CancellationToken ct = default);
    /// <summary>Notices relevant to the signed-in tenant (their property + global).</summary>
    Task<IReadOnlyList<NoticeDto>> GetForMeAsync(CancellationToken ct = default);
    Task<NoticeDto> CreateAsync(NoticeUpsertRequest request, CancellationToken ct = default);
    Task<NoticeDto> UpdateAsync(Guid id, NoticeUpsertRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IDocumentService
{
    /// <summary>Filtered by the caller's role and the document's visibility.</summary>
    Task<IReadOnlyList<DocumentDto>> GetAllAsync(DocumentQuery? query = null, CancellationToken ct = default);
    Task<DocumentDto> UploadAsync(DocumentUploadRequest request, CancellationToken ct = default);
    Task SetKnowledgeSourceAsync(Guid id, bool isKnowledgeSource, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IDashboardService
{
    Task<ManagerDashboardDto> GetManagerDashboardAsync(CancellationToken ct = default);
    Task<TenantDashboardDto> GetTenantDashboardAsync(CancellationToken ct = default);
    Task<WorkerDashboardDto> GetWorkerDashboardAsync(CancellationToken ct = default);
    Task<ReportDto> GetReportAsync(DateOnly from, DateOnly to, Guid? propertyId = null, CancellationToken ct = default);
}

public interface IAIService
{
    /// <summary>Describes how answers are produced, e.g. "Demo retrieval (no LLM)" or "Semantic Kernel · gpt-4o-mini".</summary>
    string Mode { get; }
    Task<AiAnswerDto> AskAsync(AiChatRequest request, CancellationToken ct = default);
    Task<TriageSuggestionDto> SuggestTriageAsync(string title, string description, CancellationToken ct = default);
    Task<string> SummariseRequestAsync(Guid requestId, CancellationToken ct = default);
}
