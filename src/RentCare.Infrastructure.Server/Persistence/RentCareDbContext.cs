using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using RentCare.Domain.Entities;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Server.Persistence;

/// <summary>
/// EF Core model for the Supabase PostgreSQL database. Table and column names are snake_case and match
/// docs/DATABASE_SCHEMA.md and database/schema.sql exactly, so Ahmed can either run the SQL script or use EF migrations.
/// NOT used at runtime until RentCare:DataMode = "Database" is implemented in the API (see handoff checklist).
/// </summary>
public sealed class RentCareDbContext(DbContextOptions<RentCareDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Tenancy> Tenancies => Set<Tenancy>();
    public DbSet<Worker> Workers => Set<Worker>();
    public DbSet<MaintenanceRequest> MaintenanceRequests => Set<MaintenanceRequest>();
    public DbSet<RequestStatusHistory> RequestStatusHistory => Set<RequestStatusHistory>();
    public DbSet<RequestNote> RequestNotes => Set<RequestNote>();
    public DbSet<RequestAttachment> RequestAttachments => Set<RequestAttachment>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<WorkUpdate> WorkUpdates => Set<WorkUpdate>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<PropertyNotice> PropertyNotices => Set<PropertyNotice>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254).IsRequired();
            e.Property(x => x.FullName).HasMaxLength(80).IsRequired();
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(16);
            e.Ignore(x => x.Initials);
        });

        b.Entity<Property>(e =>
        {
            e.ToTable("properties");
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Code).HasMaxLength(5).IsRequired();
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ManagerUserId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Unit>(e =>
        {
            e.ToTable("units");
            e.HasIndex(x => new { x.PropertyId, x.UnitNumber }).IsUnique();
            e.Property(x => x.UnitNumber).HasMaxLength(12).IsRequired();
            e.Property(x => x.MonthlyRent).HasPrecision(10, 2);
            e.Property(x => x.AreaSqm).HasPrecision(8, 2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            e.HasOne(x => x.Property).WithMany(p => p.Units).HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Tenant>(e =>
        {
            e.ToTable("tenants");
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasOne(x => x.User).WithOne().HasForeignKey<Tenant>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.ActiveTenancy);
        });

        b.Entity<Tenancy>(e =>
        {
            e.ToTable("tenancies");
            e.HasIndex(x => new { x.UnitId, x.StartDate });
            e.Property(x => x.MonthlyRent).HasPrecision(10, 2);
            e.Property(x => x.Deposit).HasPrecision(10, 2);
            e.HasOne(x => x.Tenant).WithMany(t => t.Tenancies).HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Unit).WithMany(u => u.Tenancies).HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.IsActive);
        });

        b.Entity<Worker>(e =>
        {
            e.ToTable("workers");
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasOne(x => x.User).WithOne().HasForeignKey<Worker>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Availability).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.HourlyRate).HasPrecision(8, 2);
            // Stored as text[] in PostgreSQL
            e.Property(x => x.Specialisations)
                .HasConversion(
                    v => v.Select(c => c.ToString()).ToArray(),
                    v => v.Select(Enum.Parse<MaintenanceCategory>).ToList(),
                    new ValueComparer<List<MaintenanceCategory>>((a, c) => a!.SequenceEqual(c!), v => v.Aggregate(0, (h, x) => HashCode.Combine(h, x)), v => v.ToList()));
        });

        b.Entity<MaintenanceRequest>(e =>
        {
            e.ToTable("maintenance_requests");
            e.HasIndex(x => x.ReferenceNumber).IsUnique();
            e.HasIndex(x => new { x.Status, x.Priority });
            e.HasIndex(x => x.PropertyId);
            e.HasIndex(x => x.TenantId);
            e.HasIndex(x => x.CreatedAt);
            e.Property(x => x.ReferenceNumber).HasMaxLength(20).IsRequired();
            e.Property(x => x.Title).HasMaxLength(90).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000).IsRequired();
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).UsePropertyAccessMode(PropertyAccessMode.Property);
            e.HasOne(x => x.Property).WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Tenant).WithMany(t => t.Requests).HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Attachments).WithOne().HasForeignKey(a => a.MaintenanceRequestId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.StatusHistory).WithOne().HasForeignKey(h => h.MaintenanceRequestId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Notes).WithOne().HasForeignKey(n => n.MaintenanceRequestId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.WorkOrder).WithOne(w => w.MaintenanceRequest).HasForeignKey<WorkOrder>(w => w.MaintenanceRequestId);
            e.Ignore(x => x.IsOpen);
        });

        b.Entity<RequestStatusHistory>(e =>
        {
            e.ToTable("request_status_history");
            e.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.MaintenanceRequestId, x.CreatedAt });
        });

        b.Entity<RequestNote>(e => { e.ToTable("request_notes"); e.Property(x => x.Body).HasMaxLength(2000); });

        b.Entity<RequestAttachment>(e =>
        {
            e.ToTable("request_attachments");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.StoragePath).HasMaxLength(400).IsRequired();
            e.Ignore(x => x.Url); // resolved at read time via signed URLs
            e.HasOne<WorkOrder>().WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<WorkOrder>(e =>
        {
            e.ToTable("work_orders");
            // Many work orders per request over time (reassignments) are allowed in SQL; EF tracks the latest one.
            e.HasIndex(x => new { x.WorkerId, x.Status });
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.EstimatedHours).HasPrecision(5, 2);
            e.Property(x => x.ActualHours).HasPrecision(5, 2);
            e.HasOne(x => x.Worker).WithMany(w => w.WorkOrders).HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Updates).WithOne().HasForeignKey(u => u.WorkOrderId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.IsActive);
        });

        b.Entity<WorkUpdate>(e =>
        {
            e.ToTable("work_updates");
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.NewStatus).HasConversion<string>().HasMaxLength(16);
        });

        b.Entity<Notification>(e =>
        {
            e.ToTable("notifications");
            e.HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt });
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(24);
            e.HasOne(x => x.User).WithMany(u => u.Notifications).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PropertyNotice>(e =>
        {
            e.ToTable("property_notices");
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(16);
            e.HasOne(x => x.Property).WithMany(p => p.Notices).HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Document>(e =>
        {
            e.ToTable("documents");
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Visibility).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => x.IsKnowledgeSource);
        });

        b.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs");
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.HasIndex(x => x.CreatedAt);
        });

        // snake_case columns to match the SQL script
        foreach (var entity in b.Model.GetEntityTypes())
        foreach (var property in entity.GetProperties())
            property.SetColumnName(ToSnake(property.Name));
    }

    public static string ToSnake(string name)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
