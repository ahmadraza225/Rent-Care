using RentCare.Domain.Enums;

namespace RentCare.Application.Contracts;

// ───────────── Identity ─────────────
public sealed record UserDto(Guid Id, string Email, string FullName, string? Phone, UserRole Role, string? AvatarUrl = null)
{
    public string Initials =>
        string.Concat(FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpperInvariant(p[0])));
    public string FirstName => FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? FullName;
}

public sealed record AuthSession(UserDto User, string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt, bool IsDemo);

// ───────────── Portfolio ─────────────
public sealed record PropertyDto(
    Guid Id, string Name, string Code, string AddressLine, string City, string PostalCode, PropertyType Type,
    int? YearBuilt, string? Description, int TotalUnits, int OccupiedUnits, int OpenRequests, string? ManagerName)
{
    public int VacantUnits => TotalUnits - OccupiedUnits;
    public double OccupancyRate => TotalUnits == 0 ? 0 : OccupiedUnits / (double)TotalUnits;
    public string FullAddress => $"{AddressLine}, {City} {PostalCode}";
}

public sealed record UnitDto(
    Guid Id, Guid PropertyId, string PropertyName, string UnitNumber, int Floor, int Bedrooms, int Bathrooms,
    decimal AreaSqm, decimal MonthlyRent, UnitStatus Status, Guid? CurrentTenantId, string? CurrentTenantName,
    DateOnly? LeaseEnd, int OpenRequests);

public sealed record TenantDto(
    Guid Id, Guid UserId, string FullName, string Email, string? Phone,
    Guid? PropertyId, string? PropertyName, Guid? UnitId, string? UnitNumber,
    DateOnly? LeaseStart, DateOnly? LeaseEnd, decimal? MonthlyRent,
    string? EmergencyContactName, string? EmergencyContactPhone, int OpenRequests, int TotalRequests)
{
    public bool HasActiveTenancy => UnitId is not null;
}

public sealed record TenancyHistoryDto(Guid Id, string TenantName, string UnitNumber, DateOnly StartDate, DateOnly? EndDate, decimal MonthlyRent);

/// <summary>What a tenant sees on "My property".</summary>
public sealed record MyHomeDto(
    TenantDto Tenant, PropertyDto Property, UnitDto Unit,
    string ManagerName, string ManagerEmail, string ManagerPhone, string OfficeHours, string EmergencyLine);

public sealed record WorkerDto(
    Guid Id, Guid UserId, string FullName, string Email, string? Phone, string? CompanyName,
    IReadOnlyList<MaintenanceCategory> Specialisations, WorkerAvailability Availability, decimal? HourlyRate,
    double Rating, int ActiveJobs, int CompletedJobs, int MaxConcurrentJobs)
{
    public double Utilisation => MaxConcurrentJobs == 0 ? 0 : Math.Min(1, ActiveJobs / (double)MaxConcurrentJobs);
    public string Initials =>
        string.Concat(FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpperInvariant(p[0])));
}

// ───────────── Maintenance ─────────────
public sealed record MaintenanceRequestSummaryDto(
    Guid Id, string ReferenceNumber, string Title, MaintenanceCategory Category, Priority Priority, RequestStatus Status,
    Guid PropertyId, string PropertyName, string UnitNumber, Guid TenantId, string TenantName,
    Guid? AssignedWorkerId, string? AssignedWorkerName, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? ScheduledFor, int PhotoCount)
{
    public bool IsOpen => Status is not (RequestStatus.Approved or RequestStatus.Rejected);
    public bool IsOverdue(DateTimeOffset now) =>
        IsOpen && Status is RequestStatus.Submitted or RequestStatus.UnderReview &&
        (now - CreatedAt).TotalHours > Domain.Workflow.MaintenanceWorkflow.TargetResponseHours(Priority);
}

public sealed record AttachmentDto(
    Guid Id, AttachmentKind Kind, string FileName, string ContentType, long SizeBytes, string? Url,
    string UploadedByName, DateTimeOffset UploadedAt);

public sealed record TimelineEntryDto(RequestStatus Status, string Title, string? Note, string ActorName, DateTimeOffset OccurredAt);

public sealed record RequestNoteDto(Guid Id, string AuthorName, UserRole AuthorRole, string Body, bool IsInternal, DateTimeOffset CreatedAt);

public sealed record WorkUpdateDto(Guid Id, WorkUpdateType Type, string Message, string AuthorName, DateTimeOffset CreatedAt, WorkOrderStatus? NewStatus);

public sealed record WorkOrderDto(
    Guid Id, Guid MaintenanceRequestId, string ReferenceNumber, string Title, string Description,
    MaintenanceCategory Category, Priority Priority, RequestStatus RequestStatus, WorkOrderStatus Status,
    Guid WorkerId, string WorkerName, string PropertyName, string PropertyAddress, string UnitNumber,
    string TenantName, string? TenantPhone, string? AccessInstructions, bool PermissionToEnter,
    DateTimeOffset AssignedAt, DateTimeOffset? ScheduledFor, DateTimeOffset? AcceptedAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt,
    decimal? EstimatedHours, decimal? ActualHours, string? ManagerInstructions, string? CompletionSummary,
    IReadOnlyList<WorkUpdateDto> Updates, IReadOnlyList<AttachmentDto> Photos)
{
    public IEnumerable<AttachmentDto> IssuePhotos => Photos.Where(p => p.Kind == AttachmentKind.IssuePhoto);
    public IEnumerable<AttachmentDto> BeforePhotos => Photos.Where(p => p.Kind == AttachmentKind.BeforePhoto);
    public IEnumerable<AttachmentDto> AfterPhotos => Photos.Where(p => p.Kind == AttachmentKind.AfterPhoto);
    public bool IsActive => Status is WorkOrderStatus.Pending or WorkOrderStatus.Accepted or WorkOrderStatus.InProgress;
}

public sealed record MaintenanceRequestDetailDto(
    MaintenanceRequestSummaryDto Summary, string Description,
    DateOnly? PreferredVisitDate, string? PreferredTimeWindow, string? AccessInstructions, bool PermissionToEnter,
    string? TenantPhone, string? TenantEmail, string PropertyAddress,
    IReadOnlyList<AttachmentDto> Attachments, IReadOnlyList<TimelineEntryDto> Timeline,
    IReadOnlyList<RequestNoteDto> Notes, WorkOrderDto? WorkOrder, IReadOnlyList<RequestStatus> AllowedNextStatuses)
{
    public Guid Id => Summary.Id;
    public RequestStatus Status => Summary.Status;
}

// ───────────── Communication ─────────────
public sealed record NotificationDto(Guid Id, NotificationType Type, string Title, string Message, Guid? MaintenanceRequestId, bool IsRead, DateTimeOffset CreatedAt);

public sealed record NoticeDto(
    Guid Id, Guid? PropertyId, string PropertyName, string Title, string Body, NoticeCategory Category,
    bool IsPinned, DateTimeOffset PublishedAt, DateTimeOffset? ExpiresAt, string AuthorName);

public sealed record DocumentDto(
    Guid Id, string Title, DocumentCategory Category, DocumentVisibility Visibility, string FileName, string ContentType,
    long SizeBytes, Guid? PropertyId, string? PropertyName, bool IsKnowledgeSource, DateTimeOffset UploadedAt,
    string UploadedByName, string? Url);

// ───────────── Dashboards & reports ─────────────
public sealed record ChartPoint(string Label, double Value, string? Key = null);

public sealed record ActivityItemDto(string Actor, string Action, string Subject, Guid? RequestId, DateTimeOffset OccurredAt, string Kind);

public sealed record WorkerLoadDto(Guid WorkerId, string WorkerName, string Specialisation, int Active, int Capacity, WorkerAvailability Availability);

public sealed record ManagerDashboardDto(
    int TotalProperties, int TotalUnits, int OccupiedUnits, int VacantUnits, int TotalTenants,
    int OpenRequests, int UrgentRequests, int CompletedJobs, int AwaitingApproval, double AvgResolutionHours,
    IReadOnlyList<MaintenanceRequestSummaryDto> RecentRequests,
    IReadOnlyList<ActivityItemDto> RecentActivity,
    IReadOnlyList<ChartPoint> StatusBreakdown,
    IReadOnlyList<ChartPoint> CategoryBreakdown,
    IReadOnlyList<WorkerLoadDto> WorkerLoad);

public sealed record TenantDashboardDto(
    string PropertyName, string UnitNumber, int ActiveRequests, int CompletedRequests,
    IReadOnlyList<MaintenanceRequestSummaryDto> ActiveRequestList,
    IReadOnlyList<TimelineEntryDto> RecentUpdates,
    IReadOnlyList<NoticeDto> LatestNotices, int UnreadNotifications);

public sealed record WorkerDashboardDto(
    string WorkerName, WorkerAvailability Availability, int Assigned, int Pending, int InProgress, int CompletedThisMonth,
    IReadOnlyList<WorkOrderDto> TodaySchedule, IReadOnlyList<WorkOrderDto> NeedsAction, int UnreadNotifications);

public sealed record ReportDto(
    DateOnly From, DateOnly To, int RequestsCreated, int RequestsResolved, double AvgResolutionHours, double SlaCompliance,
    double ReopenRate, IReadOnlyList<ChartPoint> RequestsPerMonth, IReadOnlyList<ChartPoint> ByCategory,
    IReadOnlyList<ChartPoint> ByPriority, IReadOnlyList<ChartPoint> ByProperty, IReadOnlyList<WorkerPerformanceDto> WorkerPerformance);

public sealed record WorkerPerformanceDto(string WorkerName, int Completed, double AvgHours, double Rating, int Reopened);

public sealed record ScheduleItemDto(Guid WorkOrderId, Guid RequestId, string ReferenceNumber, string Title, Guid WorkerId, string WorkerName,
    string PropertyName, string UnitNumber, DateTimeOffset ScheduledFor, decimal? EstimatedHours, Priority Priority, WorkOrderStatus Status);

// ───────────── AI ─────────────
public sealed record AiSourceDto(Guid DocumentId, string Title, string Snippet, double Score);

public sealed record AiAnswerDto(string Answer, IReadOnlyList<AiSourceDto> Sources, string Mode, IReadOnlyList<string> FollowUps);

public sealed record AiChatMessage(string Role, string Content);

public sealed record TriageSuggestionDto(MaintenanceCategory Category, Priority Priority, double Confidence, string Reason, string? SafetyAdvice);
