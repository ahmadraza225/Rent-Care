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
        _ => "slate"
    };

    /// <summary>Hex colours for charts, aligned with the badge tones.</summary>
    public static string ChartColor(string? key) => key switch
    {
        nameof(RequestStatus.Submitted) => "#8b8b98",
        nameof(RequestStatus.UnderReview) => "#6554c0",
        nameof(RequestStatus.Assigned) => "#9b1c3f",
        nameof(RequestStatus.Accepted) => "#0e7490",
        nameof(RequestStatus.InProgress) => "#d08a1d",
        nameof(RequestStatus.Completed) => "#3f8fb0",
        nameof(RequestStatus.Approved) => "#2f8a5b",
        nameof(RequestStatus.Reopened) => "#c2570c",
        nameof(RequestStatus.Rejected) => "#b42318",
        nameof(Priority.Emergency) => "#b42318",
        nameof(Priority.High) => "#d08a1d",
        nameof(Priority.Medium) => "#8b8b98",
        nameof(Priority.Low) => "#d3d3da",
        _ => "#9b1c3f"
    };

    public static readonly string[] Series = ["#9b1c3f", "#0e7490", "#d08a1d", "#6554c0", "#2f8a5b", "#8b8b98", "#3f8fb0", "#c2570c", "#d3d3da"];

    public static string AvatarColor(string name) => "c" + ((name.Aggregate(7, (h, c) => unchecked(h * 31 + c)) % 5 + 5) % 5 + 1);
}
