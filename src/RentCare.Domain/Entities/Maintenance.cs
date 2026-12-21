using RentCare.Domain.Common;
using RentCare.Domain.Enums;
using RentCare.Domain.Workflow;

namespace RentCare.Domain.Entities;

/// <summary>
/// Aggregate root for the maintenance workflow. All status changes go through
/// <see cref="ChangeStatus"/>, which validates the transition and records history.
/// </summary>
public class MaintenanceRequest : Entity
{
    /// <summary>Human readable unique reference, e.g. RC-24017.</summary>
    public string ReferenceNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public MaintenanceCategory Category { get; set; }
    public Priority Priority { get; set; } = Priority.Medium;
    public RequestStatus Status { get; private set; } = RequestStatus.Submitted;

    public Guid PropertyId { get; set; }
    public Property? Property { get; set; }
    public Guid UnitId { get; set; }
    public Unit? Unit { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public DateOnly? PreferredVisitDate { get; set; }
    public string? PreferredTimeWindow { get; set; }
    public string? AccessInstructions { get; set; }
    public bool PermissionToEnter { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }

    public ICollection<RequestAttachment> Attachments { get; set; } = new List<RequestAttachment>();
    public ICollection<RequestStatusHistory> StatusHistory { get; set; } = new List<RequestStatusHistory>();
    public ICollection<RequestNote> Notes { get; set; } = new List<RequestNote>();
    public WorkOrder? WorkOrder { get; set; }

    public bool IsOpen => Status is not (RequestStatus.Approved or RequestStatus.Rejected);

    /// <summary>Used by seeders/ORM to restore a persisted status without recording a transition.</summary>
    public void RestoreStatus(RequestStatus status) => Status = status;

    public RequestStatusHistory ChangeStatus(RequestStatus next, Guid changedByUserId, string? note = null)
    {
        MaintenanceWorkflow.EnsureCanTransition(Status, next);
        var entry = new RequestStatusHistory
        {
            MaintenanceRequestId = Id,
            FromStatus = Status,
            ToStatus = next,
            ChangedByUserId = changedByUserId,
            Note = note
        };
        Status = next;
        if (next == RequestStatus.Approved) ResolvedAt = DateTimeOffset.UtcNow;
        if (next == RequestStatus.Reopened) ResolvedAt = null;
        StatusHistory.Add(entry);
        Touch();
        return entry;
    }
}

public class RequestStatusHistory : Entity
{
    public Guid MaintenanceRequestId { get; set; }
    public RequestStatus? FromStatus { get; set; }
    public RequestStatus ToStatus { get; set; }
    public Guid ChangedByUserId { get; set; }
    public string? Note { get; set; }
}

/// <summary>Comment on a request. Internal notes are visible to managers only.</summary>
public class RequestNote : Entity
{
    public Guid MaintenanceRequestId { get; set; }
    public Guid AuthorUserId { get; set; }
    public string Body { get; set; } = string.Empty;
    public bool IsInternal { get; set; }
}

public class RequestAttachment : Entity
{
    public Guid MaintenanceRequestId { get; set; }
    public Guid? WorkOrderId { get; set; }
    public AttachmentKind Kind { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "image/jpeg";
    public long SizeBytes { get; set; }
    /// <summary>Path inside the Supabase Storage bucket "maintenance-photos".</summary>
    public string StoragePath { get; set; } = string.Empty;
    /// <summary>Signed or public URL resolved at read time. Demo mode stores a data URL here.</summary>
    public string? Url { get; set; }
    public Guid UploadedByUserId { get; set; }
}

/// <summary>Assignment of a request to a worker. One request has at most one active work order.</summary>
public class WorkOrder : Entity
{
    public Guid MaintenanceRequestId { get; set; }
    public MaintenanceRequest? MaintenanceRequest { get; set; }
    public Guid WorkerId { get; set; }
    public Worker? Worker { get; set; }
    public WorkOrderStatus Status { get; set; } = WorkOrderStatus.Pending;
    public DateTimeOffset? ScheduledFor { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public decimal? EstimatedHours { get; set; }
    public decimal? ActualHours { get; set; }
    public string? ManagerInstructions { get; set; }
    public string? CompletionSummary { get; set; }

    public ICollection<WorkUpdate> Updates { get; set; } = new List<WorkUpdate>();

    public bool IsActive => Status is WorkOrderStatus.Pending or WorkOrderStatus.Accepted or WorkOrderStatus.InProgress;
}

/// <summary>Progress update posted by a worker against a work order.</summary>
public class WorkUpdate : Entity
{
    public Guid WorkOrderId { get; set; }
    public Guid AuthorUserId { get; set; }
    public WorkUpdateType Type { get; set; }
    public string Message { get; set; } = string.Empty;
    public WorkOrderStatus? NewStatus { get; set; }
}
