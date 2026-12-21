using RentCare.Domain.Common;
using RentCare.Domain.Enums;

namespace RentCare.Domain.Workflow;

/// <summary>
/// The single source of truth for allowed maintenance request status transitions.
///
///   Submitted ──► UnderReview ──► Assigned ──► Accepted ──► InProgress ──► Completed ──► Approved
///       │              │             │  ▲          │                          │             │
///       └──► Rejected ◄┘             │  └── Reopened ◄──────────────────────────┘◄────────────┘
///                                    └──► UnderReview (worker declined)
/// </summary>
public static class MaintenanceWorkflow
{
    private static readonly IReadOnlyDictionary<RequestStatus, RequestStatus[]> Transitions =
        new Dictionary<RequestStatus, RequestStatus[]>
        {
            [RequestStatus.Submitted] = [RequestStatus.UnderReview, RequestStatus.Assigned, RequestStatus.Rejected],
            [RequestStatus.UnderReview] = [RequestStatus.Assigned, RequestStatus.Rejected],
            [RequestStatus.Assigned] = [RequestStatus.Accepted, RequestStatus.UnderReview, RequestStatus.Assigned],
            [RequestStatus.Accepted] = [RequestStatus.InProgress, RequestStatus.UnderReview],
            [RequestStatus.InProgress] = [RequestStatus.Completed],
            [RequestStatus.Completed] = [RequestStatus.Approved, RequestStatus.Reopened],
            [RequestStatus.Approved] = [RequestStatus.Reopened],
            [RequestStatus.Rejected] = [RequestStatus.Reopened],
            [RequestStatus.Reopened] = [RequestStatus.UnderReview, RequestStatus.Assigned, RequestStatus.Rejected],
        };

    /// <summary>The ordered "happy path" used to draw the progress timeline.</summary>
    public static readonly RequestStatus[] HappyPath =
    [
        RequestStatus.Submitted, RequestStatus.UnderReview, RequestStatus.Assigned, RequestStatus.Accepted,
        RequestStatus.InProgress, RequestStatus.Completed, RequestStatus.Approved
    ];

    public static IReadOnlyList<RequestStatus> NextStatuses(RequestStatus current) =>
        Transitions.TryGetValue(current, out var next) ? next : [];

    public static bool CanTransition(RequestStatus from, RequestStatus to) => NextStatuses(from).Contains(to);

    public static void EnsureCanTransition(RequestStatus from, RequestStatus to)
    {
        if (!CanTransition(from, to))
            throw new DomainException($"A request cannot move from {from} to {to}.", "invalid_transition");
    }

    /// <summary>Statuses a worker is allowed to set on their own job.</summary>
    public static bool IsWorkerTransition(RequestStatus to) =>
        to is RequestStatus.Accepted or RequestStatus.InProgress or RequestStatus.Completed;

    /// <summary>Default response-time target in hours (SLA) per priority.</summary>
    public static int TargetResponseHours(Priority priority) => priority switch
    {
        Priority.Emergency => 4,
        Priority.High => 24,
        Priority.Medium => 72,
        _ => 168
    };

    /// <summary>Maps a request status onto the corresponding work-order status (if a work order exists).</summary>
    public static WorkOrderStatus? ToWorkOrderStatus(RequestStatus status) => status switch
    {
        RequestStatus.Assigned => WorkOrderStatus.Pending,
        RequestStatus.Accepted => WorkOrderStatus.Accepted,
        RequestStatus.InProgress => WorkOrderStatus.InProgress,
        RequestStatus.Completed => WorkOrderStatus.Completed,
        RequestStatus.Approved => WorkOrderStatus.Closed,
        _ => null
    };
}
