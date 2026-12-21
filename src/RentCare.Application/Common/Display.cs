using RentCare.Domain.Enums;

namespace RentCare.Application.Common;

/// <summary>Human-friendly labels for enums. Keeps wording consistent across web, mobile and API.</summary>
public static class Display
{
    public static string Label(RequestStatus s) => s switch
    {
        RequestStatus.UnderReview => "Under review",
        RequestStatus.InProgress => "In progress",
        _ => s.ToString()
    };

    public static string Label(MaintenanceCategory c) => c switch
    {
        MaintenanceCategory.AirConditioning => "Air conditioning",
        MaintenanceCategory.StructuralDamage => "Structural damage",
        MaintenanceCategory.PestControl => "Pest control",
        _ => c.ToString()
    };

    public static string Label(WorkOrderStatus s) => s switch
    {
        WorkOrderStatus.Pending => "Awaiting acceptance",
        WorkOrderStatus.InProgress => "In progress",
        _ => s.ToString()
    };

    public static string Label(UnitStatus s) => s switch
    {
        UnitStatus.UnderMaintenance => "Under maintenance",
        _ => s.ToString()
    };

    public static string Label(PropertyType t) => t switch
    {
        PropertyType.ApartmentBuilding => "Apartment building",
        PropertyType.MixedUse => "Mixed use",
        PropertyType.StudentHousing => "Student housing",
        _ => t.ToString()
    };

    public static string Label(WorkerAvailability a) => a switch
    {
        WorkerAvailability.OffDuty => "Off duty",
        _ => a.ToString()
    };

    public static string Label(DocumentVisibility v) => v switch
    {
        DocumentVisibility.ManagersOnly => "Managers only",
        _ => v.ToString()
    };

    public static string Label(Priority p) => p.ToString();
    public static string Label(NoticeCategory c) => c.ToString();
    public static string Label(DocumentCategory c) => c.ToString();
    public static string Label(UserRole r) => r == UserRole.Manager ? "Property manager" : r.ToString();

    /// <summary>Short sentence describing what a status means to a tenant.</summary>
    public static string TenantExplanation(RequestStatus s) => s switch
    {
        RequestStatus.Submitted => "We've received your request. The management team will review it shortly.",
        RequestStatus.UnderReview => "The property manager is reviewing your request.",
        RequestStatus.Assigned => "A maintenance professional has been assigned.",
        RequestStatus.Accepted => "The technician has accepted the job and will visit as scheduled.",
        RequestStatus.InProgress => "Repair work is underway.",
        RequestStatus.Completed => "The technician has finished. The manager is checking the work.",
        RequestStatus.Approved => "The repair has been signed off. This request is closed.",
        RequestStatus.Rejected => "This request was declined. See the note from your manager.",
        RequestStatus.Reopened => "The request has been reopened for further work.",
        _ => ""
    };

    public static string FileSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes / (1024d * 1024d):0.#} MB"
    };

    public static string Relative(DateTimeOffset when, DateTimeOffset? now = null)
    {
        var diff = (now ?? DateTimeOffset.UtcNow) - when;
        if (diff.TotalSeconds < 0) return when.LocalDateTime.ToString("d MMM, HH:mm");
        if (diff.TotalMinutes < 1) return "just now";
        if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes} min ago";
        if (diff.TotalHours < 24) return $"{(int)diff.TotalHours} h ago";
        if (diff.TotalDays < 7) return $"{(int)diff.TotalDays} d ago";
        return when.LocalDateTime.ToString("d MMM yyyy");
    }
}
