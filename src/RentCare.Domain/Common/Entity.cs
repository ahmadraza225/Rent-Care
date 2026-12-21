namespace RentCare.Domain.Common;

/// <summary>Base type for all persisted entities. Ids are UUIDs so they map 1:1 to Supabase/PostgreSQL uuid columns.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }

    public void Touch() => UpdatedAt = DateTimeOffset.UtcNow;
}

/// <summary>Thrown when a business rule in the domain is violated (e.g. an invalid status transition).</summary>
public sealed class DomainException(string message, string code = "domain_rule") : Exception(message)
{
    public string Code { get; } = code;
}
