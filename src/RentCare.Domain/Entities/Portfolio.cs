using RentCare.Domain.Common;
using RentCare.Domain.Enums;

namespace RentCare.Domain.Entities;

public class Property : Entity
{
    public string Name { get; set; } = string.Empty;
    /// <summary>Short code used in request references, e.g. "HBR".</summary>
    public string Code { get; set; } = string.Empty;
    public string AddressLine { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;
    public PropertyType Type { get; set; }
    public int? YearBuilt { get; set; }
    public Guid? ManagerUserId { get; set; }
    public string? Description { get; set; }

    public ICollection<Unit> Units { get; set; } = new List<Unit>();
    public ICollection<PropertyNotice> Notices { get; set; } = new List<PropertyNotice>();
}

public class Unit : Entity
{
    public Guid PropertyId { get; set; }
    public Property? Property { get; set; }
    public string UnitNumber { get; set; } = string.Empty;
    public int Floor { get; set; }
    public int Bedrooms { get; set; }
    public int Bathrooms { get; set; }
    public decimal AreaSqm { get; set; }
    public decimal MonthlyRent { get; set; }
    public UnitStatus Status { get; set; } = UnitStatus.Vacant;

    public ICollection<Tenancy> Tenancies { get; set; } = new List<Tenancy>();
}

/// <summary>Announcement published to tenants of a property (or all properties when PropertyId is null).</summary>
public class PropertyNotice : Entity
{
    public Guid? PropertyId { get; set; }
    public Property? Property { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public NoticeCategory Category { get; set; }
    public bool IsPinned { get; set; }
    public DateTimeOffset PublishedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAt { get; set; }
    public Guid AuthorUserId { get; set; }
}

public class Document : Entity
{
    public Guid? PropertyId { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? TenantId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DocumentCategory Category { get; set; }
    public DocumentVisibility Visibility { get; set; } = DocumentVisibility.ManagersOnly;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/pdf";
    public long SizeBytes { get; set; }
    /// <summary>Path inside the Supabase Storage bucket "documents".</summary>
    public string StoragePath { get; set; } = string.Empty;
    /// <summary>Signed URL resolved at read time (not persisted).</summary>
    public string? Url { get; set; }
    /// <summary>Uploaded bytes waiting to be written to file storage (not persisted in the database).</summary>
    public byte[]? PendingContent { get; set; }
    /// <summary>When true the document is an approved knowledge source for the RAG assistant.</summary>
    public bool IsKnowledgeSource { get; set; }
    /// <summary>Plain-text body used for indexing (extracted on upload by the backend).</summary>
    public string? ExtractedText { get; set; }
    public Guid UploadedByUserId { get; set; }
}

/// <summary>Single-use code that lets a new tenant or worker register. Tenant codes are linked to a unit.</summary>
public class InviteCode : Entity
{
    public string Code { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public Guid? UnitId { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}

public class Notification : Entity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public NotificationType Type { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public Guid? MaintenanceRequestId { get; set; }
    public bool IsRead { get; set; }
    public DateTimeOffset? ReadAt { get; set; }

    public void MarkRead()
    {
        if (IsRead) return;
        IsRead = true;
        ReadAt = DateTimeOffset.UtcNow;
    }
}

public class AuditLog : Entity
{
    public Guid? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public Guid? EntityId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
}
