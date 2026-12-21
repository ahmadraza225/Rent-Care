using RentCare.Domain.Enums;

namespace RentCare.Shared.Components;

/// <summary>Single mapping of statuses to tones so colours stay consistent everywhere.</summary>
public static class Tones
{
    public static string For(RequestStatus s) => s switch
    {
        RequestStatus.Submitted => "slate",
        RequestStatus.UnderReview => "violet",
        RequestStatus.Assigned => "blue",
        RequestStatus.Accepted => "teal",
        RequestStatus.InProgress => "amber",
        RequestStatus.Completed => "teal",
        RequestStatus.Approved => "green",
        RequestStatus.Rejected => "red",
        RequestStatus.Reopened => "orange",
        _ => "slate"
    };

    public static string For(WorkOrderStatus s) => s switch
    {
        WorkOrderStatus.Pending => "blue",
        WorkOrderStatus.Accepted => "teal",
        WorkOrderStatus.InProgress => "amber",
        WorkOrderStatus.Completed => "teal",
        WorkOrderStatus.Closed => "green",
        WorkOrderStatus.Declined or WorkOrderStatus.Cancelled => "slate",
        _ => "slate"
    };

    public static string For(UnitStatus s) => s switch
    {
        UnitStatus.Occupied => "green",
        UnitStatus.Vacant => "slate",
        _ => "amber"
    };

    public static string For(WorkerAvailability a) => a switch
    {
        WorkerAvailability.Available => "green",
        WorkerAvailability.Busy => "amber",
        _ => "slate"
    };

    public static string For(NoticeCategory c) => c switch
    {
        NoticeCategory.Maintenance => "amber",
        NoticeCategory.Safety => "red",
        NoticeCategory.Event => "violet",
        _ => "blue"
    };

    /// <summary>Hex colours for charts, aligned with the badge tones.</summary>
    public static string ChartColor(string? key) => key switch
    {
        nameof(RequestStatus.Submitted) => "#c9b3bb",
        nameof(RequestStatus.UnderReview) => "#243a66",
        nameof(RequestStatus.Assigned) => "#d1305f",
        nameof(RequestStatus.Accepted) => "#881144",
        nameof(RequestStatus.InProgress) => "#ec8499",
        nameof(RequestStatus.Completed) => "#ff69b4",
        nameof(RequestStatus.Approved) => "#2f8a5b",
        nameof(RequestStatus.Reopened) => "#e0763a",
        nameof(Priority.Emergency) => "#800021",
        nameof(Priority.High) => "#ec8499",
        nameof(Priority.Medium) => "#d1305f",
        nameof(Priority.Low) => "#c9b3bb",
        _ => "#d1305f"
    };

    public static readonly string[] Series = ["#800021", "#881144", "#d1305f", "#ec8499", "#ff69b4", "#243a66", "#f4c3cf", "#4a0717", "#c9b3bb"];

    public static string AvatarColor(string name) => "c" + ((name.Aggregate(7, (h, c) => unchecked(h * 31 + c)) % 5 + 5) % 5 + 1);
}
