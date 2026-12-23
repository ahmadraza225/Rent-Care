using System.ComponentModel.DataAnnotations;
using RentCare.Application.Common;
using RentCare.Domain.Enums;

namespace RentCare.Application.Contracts;

// Request models are mutable classes so Blazor EditForm can bind to them directly.
// The same DataAnnotations are re-validated server-side through ModelValidator.EnsureValid.

public sealed class LoginRequest
{
    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter your password.")]
    [MinLength(6, ErrorMessage = "Password must be at least 6 characters.")]
    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; } = true;
}

public sealed class RegisterRequest
{
    [Required(ErrorMessage = "Enter your full name."), StringLength(80, MinimumLength = 3, ErrorMessage = "Name must be 3–80 characters.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter your email address."), EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [Phone(ErrorMessage = "Enter a valid phone number.")]
    public string? Phone { get; set; }

    /// <summary>Optional for tenants and workers, required for managers. A code decides the role and, for tenants, the home.</summary>
    [RegularExpression(@"^\s*[A-Za-z0-9]{6,12}\s*$", ErrorMessage = "Invitation codes are 6–12 letters and numbers.")]
    public string? InviteCode { get; set; }

    /// <summary>The vacant home a tenant chose when signing up without a code.</summary>
    public Guid? UnitId { get; set; }
    /// <summary>Trades of a new maintenance worker.</summary>
    public List<MaintenanceCategory> Specialisations { get; set; } = [];
    [StringLength(80, ErrorMessage = "Use at most 80 characters.")]
    public string? CompanyName { get; set; }

    [Required(ErrorMessage = "Choose a password."), StringLength(72, MinimumLength = 6, ErrorMessage = "Use 6–72 characters.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Confirm your password."), Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    public UserRole Role { get; set; } = UserRole.Tenant;

    [MustBeTrue(ErrorMessage = "Please accept the terms of use.")]
    public bool AcceptTerms { get; set; }
}

public sealed class ForgotPasswordRequest
{
    [Required(ErrorMessage = "Enter your email address."), EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;
}

/// <summary>New password plus the access token from the link in the recovery email.</summary>
public sealed record AvailableHomeDto(Guid UnitId, string PropertyName, string City, string UnitNumber, int Bedrooms, decimal MonthlyRent);
public sealed record InvitationDto(string Code, UserRole Role, string? Home);
public sealed class CreateInvitationRequest
{
    public UserRole Role { get; set; } = UserRole.Tenant;
    public Guid? UnitId { get; set; }
}

public sealed class ResetPasswordRequest
{
    [Required(ErrorMessage = "This reset link is not valid. Request a new one.")]
    public string AccessToken { get; set; } = string.Empty;
    [Required(ErrorMessage = "Enter a new password."), StringLength(72, MinimumLength = 6, ErrorMessage = "Use 6–72 characters.")]
    public string Password { get; set; } = string.Empty;
}

public sealed class UpdateProfileRequest
{
    [Required, StringLength(80, MinimumLength = 3)]
    public string FullName { get; set; } = string.Empty;
    [Phone(ErrorMessage = "Enter a valid phone number.")]
    public string? Phone { get; set; }
}

public sealed class PropertyUpsertRequest
{
    [Required(ErrorMessage = "Property name is required."), StringLength(100)]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "A short code is required."), RegularExpression("^[A-Z]{2,5}$", ErrorMessage = "Use 2–5 capital letters, e.g. HBR.")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Address is required."), StringLength(160)]
    public string AddressLine { get; set; } = string.Empty;

    [Required(ErrorMessage = "City is required."), StringLength(80)]
    public string City { get; set; } = string.Empty;

    [Required(ErrorMessage = "Postal code is required."), StringLength(12)]
    public string PostalCode { get; set; } = string.Empty;

    public PropertyType Type { get; set; } = PropertyType.ApartmentBuilding;

    [Range(1850, 2100, ErrorMessage = "Enter a valid year.")]
    public int? YearBuilt { get; set; }

    [StringLength(1000)]
    public string? Description { get; set; }
}

public sealed class UnitUpsertRequest
{
    [Required] public Guid PropertyId { get; set; }

    [Required(ErrorMessage = "Unit number is required."), StringLength(12)]
    public string UnitNumber { get; set; } = string.Empty;

    [Range(-2, 200, ErrorMessage = "Enter a valid floor.")] public int Floor { get; set; }
    [Range(0, 10, ErrorMessage = "0–10 bedrooms.")] public int Bedrooms { get; set; } = 1;
    [Range(1, 10, ErrorMessage = "1–10 bathrooms.")] public int Bathrooms { get; set; } = 1;
    [Range(10, 2000, ErrorMessage = "Area must be 10–2000 m².")] public decimal AreaSqm { get; set; } = 50;
    [Range(0, 100000, ErrorMessage = "Enter a valid rent.")] public decimal MonthlyRent { get; set; }
    public UnitStatus Status { get; set; } = UnitStatus.Vacant;
}

public sealed class TenantUpsertRequest
{
    [Required(ErrorMessage = "Full name is required."), StringLength(80, MinimumLength = 3)]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required."), EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [Phone(ErrorMessage = "Enter a valid phone number.")]
    public string? Phone { get; set; }

    public Guid? UnitId { get; set; }
    public DateOnly? LeaseStart { get; set; }
    public DateOnly? LeaseEnd { get; set; }

    [Range(0, 100000)] public decimal? MonthlyRent { get; set; }

    [StringLength(80)] public string? EmergencyContactName { get; set; }
    [Phone] public string? EmergencyContactPhone { get; set; }
}

public sealed class WorkerUpsertRequest
{
    [Required(ErrorMessage = "Full name is required."), StringLength(80, MinimumLength = 3)]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required."), EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Phone is required."), Phone(ErrorMessage = "Enter a valid phone number.")]
    public string? Phone { get; set; }

    [StringLength(100)] public string? CompanyName { get; set; }

    [MinLength(1, ErrorMessage = "Select at least one specialisation.")]
    public List<MaintenanceCategory> Specialisations { get; set; } = new();

    public WorkerAvailability Availability { get; set; } = WorkerAvailability.Available;

    [Range(0, 1000, ErrorMessage = "Enter a valid rate.")] public decimal? HourlyRate { get; set; }

    [Range(1, 20, ErrorMessage = "Capacity must be 1–20 jobs.")] public int MaxConcurrentJobs { get; set; } = 5;
}

public sealed record UploadFile(string FileName, string ContentType, byte[] Content)
{
    public const long MaxPhotoBytes = 10 * 1024 * 1024;
    public static readonly string[] AllowedImageTypes = ["image/jpeg", "image/png", "image/webp", "image/heic"];
    public long Size => Content.LongLength;
}

public sealed class CreateMaintenanceRequest
{
    [Required(ErrorMessage = "Give the issue a short title."), StringLength(90, MinimumLength = 5, ErrorMessage = "Title must be 5–90 characters.")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Describe the problem."), StringLength(2000, MinimumLength = 15, ErrorMessage = "Please add a bit more detail (at least 15 characters).")]
    public string Description { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a category.")]
    public MaintenanceCategory? Category { get; set; }

    public Priority Priority { get; set; } = Priority.Medium;

    [NotInPast(ErrorMessage = "Choose today or a future date.")]
    public DateOnly? PreferredVisitDate { get; set; }

    public string? PreferredTimeWindow { get; set; }

    [StringLength(500)] public string? AccessInstructions { get; set; }

    public bool PermissionToEnter { get; set; }

    [MaxLength(6, ErrorMessage = "You can attach up to 6 photos.")]
    public List<UploadFile> Photos { get; set; } = new();
}

public sealed class MaintenanceQuery
{
    public string? Search { get; set; }
    public RequestStatus? Status { get; set; }
    public Priority? Priority { get; set; }
    public MaintenanceCategory? Category { get; set; }
    public Guid? PropertyId { get; set; }
    public Guid? WorkerId { get; set; }
    public Guid? TenantId { get; set; }
    public bool OpenOnly { get; set; }
    public string SortBy { get; set; } = "newest";
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public sealed class AssignWorkerRequest
{
    [Required(ErrorMessage = "Choose a worker.")] public Guid? WorkerId { get; set; }
    public DateTimeOffset? ScheduledFor { get; set; }
    [Range(0.25, 100, ErrorMessage = "Estimate must be 0.25–100 hours.")] public decimal? EstimatedHours { get; set; }
    [StringLength(1000)] public string? Instructions { get; set; }
}

public sealed class StatusChangeRequest
{
    [Required] public RequestStatus Status { get; set; }
    [StringLength(1000)] public string? Note { get; set; }
}

public sealed class AddNoteRequest
{
    [Required(ErrorMessage = "Write a note."), StringLength(2000, MinimumLength = 2)]
    public string Body { get; set; } = string.Empty;
    public bool IsInternal { get; set; } = true;
}

public sealed class CompleteWorkRequest
{
    [Required(ErrorMessage = "Summarise the work carried out."), StringLength(2000, MinimumLength = 10, ErrorMessage = "Add at least 10 characters.")]
    public string Summary { get; set; } = string.Empty;
    [Range(0.25, 100, ErrorMessage = "Enter hours between 0.25 and 100.")] public decimal? ActualHours { get; set; }
}

public sealed class ScheduleVisitRequest
{
    [Required(ErrorMessage = "Choose a date.")] public DateOnly? Date { get; set; }
    [Required(ErrorMessage = "Choose a time.")] public TimeOnly? Time { get; set; }
    [StringLength(300)] public string? Note { get; set; }

    public DateTimeOffset? ToDateTimeOffset() =>
        Date is { } d && Time is { } t ? new DateTimeOffset(d.ToDateTime(t), TimeZoneInfo.Local.GetUtcOffset(d.ToDateTime(t))) : null;
}

public sealed class NoticeUpsertRequest
{
    public Guid? PropertyId { get; set; }
    [Required(ErrorMessage = "Title is required."), StringLength(120, MinimumLength = 4)] public string Title { get; set; } = string.Empty;
    [Required(ErrorMessage = "Write the announcement."), StringLength(4000, MinimumLength = 10)] public string Body { get; set; } = string.Empty;
    public NoticeCategory Category { get; set; } = NoticeCategory.General;
    public bool IsPinned { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
}

public sealed class DocumentUploadRequest
{
    [Required(ErrorMessage = "Title is required."), StringLength(120)] public string Title { get; set; } = string.Empty;
    public DocumentCategory Category { get; set; } = DocumentCategory.Policy;
    public DocumentVisibility Visibility { get; set; } = DocumentVisibility.Tenants;
    public Guid? PropertyId { get; set; }
    public bool IsKnowledgeSource { get; set; }
    [Required(ErrorMessage = "Choose a file.")] public UploadFile? File { get; set; }
}

public sealed class DocumentQuery
{
    public string? Search { get; set; }
    public DocumentCategory? Category { get; set; }
    public Guid? PropertyId { get; set; }
}

public sealed class AiChatRequest
{
    [Required, StringLength(1000, MinimumLength = 2)] public string Question { get; set; } = string.Empty;
    public List<AiChatMessage> History { get; set; } = new();
}
