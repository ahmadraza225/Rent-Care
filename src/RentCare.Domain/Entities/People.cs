using RentCare.Domain.Common;
using RentCare.Domain.Enums;

namespace RentCare.Domain.Entities;

/// <summary>An application account. In Supabase the Id equals auth.users.id.</summary>
public class User : Entity
{
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public UserRole Role { get; set; }
    public string? AvatarUrl { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? LastLoginAt { get; set; }

    public string Initials =>
        string.Concat(FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpperInvariant(p[0])));

    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();
}

/// <summary>Tenant profile. Linked 1:1 to a <see cref="User"/> with role Tenant.</summary>
public class Tenant : Entity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string? EmergencyContactName { get; set; }
    public string? EmergencyContactPhone { get; set; }
    public string? Notes { get; set; }

    public ICollection<Tenancy> Tenancies { get; set; } = new List<Tenancy>();
    public ICollection<MaintenanceRequest> Requests { get; set; } = new List<MaintenanceRequest>();

    public Tenancy? ActiveTenancy => Tenancies.FirstOrDefault(t => t.IsActive);
}

/// <summary>A tenancy record. A unit has many tenancies over time; at most one is active.</summary>
public class Tenancy : Entity
{
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }
    public Guid UnitId { get; set; }
    public Unit? Unit { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal MonthlyRent { get; set; }
    public decimal Deposit { get; set; }

    public bool IsActive => EndDate is null || EndDate >= DateOnly.FromDateTime(DateTime.UtcNow);
}

/// <summary>Maintenance worker / contractor profile. Linked 1:1 to a <see cref="User"/> with role Worker.</summary>
public class Worker : Entity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string? CompanyName { get; set; }
    public List<MaintenanceCategory> Specialisations { get; set; } = new();
    public WorkerAvailability Availability { get; set; } = WorkerAvailability.Available;
    public decimal? HourlyRate { get; set; }
    public double Rating { get; set; } = 5.0;
    public int MaxConcurrentJobs { get; set; } = 5;

    public ICollection<WorkOrder> WorkOrders { get; set; } = new List<WorkOrder>();

    public bool CanHandle(MaintenanceCategory category) =>
        Specialisations.Contains(category) || Specialisations.Contains(MaintenanceCategory.Other);
}
