using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users { get; set; }
    public DbSet<Customer> Customers { get; set; }
    public DbSet<CustomerCategory> CustomerCategories => Set<CustomerCategory>();
    public DbSet<Zone> Zones { get; set; }
    public DbSet<AuthSession> AuthSessions => Set<AuthSession>();
    public DbSet<RefreshCredential> RefreshCredentials => Set<RefreshCredential>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<SecurityAudit> SecurityAudits => Set<SecurityAudit>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<TeamZoneAssignment> TeamZones => Set<TeamZoneAssignment>();
    public DbSet<VisitorZoneAssignment> VisitorZones => Set<VisitorZoneAssignment>();
    public DbSet<WorkShift> WorkShifts => Set<WorkShift>();
    public DbSet<VisitorLocation> VisitorLocations => Set<VisitorLocation>();
    public DbSet<VisitPlan> VisitPlans => Set<VisitPlan>();
    public DbSet<PlannedVisit> PlannedVisits => Set<PlannedVisit>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ShiftSchedule> ShiftSchedules => Set<ShiftSchedule>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    public static bool VisitorCanServeZone(Guid? visitorId, Guid? zoneId) =>
        throw new NotSupportedException("This method is evaluated by PostgreSQL.");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<SystemSetting>(entity =>
        {
            entity.Property(setting => setting.Revision).IsConcurrencyToken();
            entity.ToTable(table => table.HasCheckConstraint("CK_SystemSettings_AlertMinutes",
                "\"ShiftReminderMinutes\" BETWEEN 1 AND 120 AND \"TrackingDisconnectedMinutes\" BETWEEN 1 AND 120"));
            entity.HasData(new SystemSetting { Id = SystemSetting.NotificationPolicyId });
        });

        modelBuilder.Entity<User>().HasIndex(u => u.Username).IsUnique();
        modelBuilder.Entity<User>().Property(u => u.Revision).IsConcurrencyToken();
        modelBuilder.Entity<AuthSession>().Property(s => s.Revision).IsConcurrencyToken();
        modelBuilder.Entity<RefreshCredential>().HasKey(t => t.Hash);
        modelBuilder.Entity<RefreshCredential>().Property(t => t.Hash).HasMaxLength(64);
        modelBuilder.Entity<RolePermission>().HasKey(p => new { p.Role, p.Permission });
        modelBuilder.Entity<RolePermission>().Property(p => p.Role).HasMaxLength(32);
        modelBuilder.Entity<RolePermission>().Property(p => p.Permission).HasMaxLength(80);
        modelBuilder.Entity<SecurityAudit>().Property(e => e.Action).HasMaxLength(80);
        modelBuilder.Entity<SecurityAudit>().Property(e => e.Detail).HasMaxLength(120);
        modelBuilder.Entity<SecurityAudit>().HasIndex(e => e.OccurredAt);

        // فعال‌سازی پشتیبانی از قابلیت‌های جغرافیایی PostGIS
        modelBuilder.HasPostgresExtension("postgis");
        
        // تعریف ستون‌های جغرافیایی با نوع Geography
        modelBuilder.Entity<Customer>()
            .Property(c => c.Location)
            .HasColumnType("geography (point)");

        modelBuilder.Entity<Zone>()
            .Property(z => z.Boundary)
            .HasColumnType("geography (polygon)");
        modelBuilder.Entity<Zone>().HasIndex(z => z.Code).IsUnique();
        modelBuilder.Entity<Zone>().HasIndex(z => z.Boundary).HasMethod("gist");
        modelBuilder.Entity<Customer>().HasIndex(c => c.Location).HasMethod("gist");
        modelBuilder.Entity<Customer>().HasIndex(c => c.CustomerCode).IsUnique();
        modelBuilder.Entity<Customer>().Property(c => c.Version).IsRowVersion();
        modelBuilder.Entity<Customer>().HasQueryFilter(c => c.DeletedAt == null);
        modelBuilder.Entity<CustomerCategory>().HasIndex(c => c.NameKey).IsUnique();
        modelBuilder.Entity<Team>().HasIndex(t => t.Code).IsUnique();
        modelBuilder.Entity<Team>().HasOne(t => t.Supervisor).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<User>().HasOne(u => u.Team).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Customer>().HasOne(c => c.AssignedVisitor).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TeamZoneAssignment>().HasKey(a => new { a.TeamId, a.ZoneId });
        modelBuilder.Entity<TeamZoneAssignment>().HasOne(a => a.Zone).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<VisitorZoneAssignment>().HasKey(a => new { a.VisitorId, a.ZoneId });
        modelBuilder.Entity<VisitorZoneAssignment>().HasOne(a => a.Zone).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.HasDbFunction(typeof(AppDbContext).GetMethod(nameof(VisitorCanServeZone))!)
            .HasName("visitor_can_serve_zone");
        modelBuilder.Entity<WorkShift>().HasOne(s => s.Visitor).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WorkShift>().HasIndex(s => s.VisitorId).IsUnique().HasFilter("\"EndedAt\" IS NULL");
        modelBuilder.Entity<WorkShift>().HasIndex(s => new { s.VisitorId, s.StartedAt });
        modelBuilder.Entity<WorkShift>().Property(s => s.LatestPoint).HasColumnType("geography (point)");
        modelBuilder.Entity<VisitorLocation>().HasKey(s => new { s.ShiftId, s.BucketStart });
        modelBuilder.Entity<VisitorLocation>().HasIndex(s => s.ObservedAt);
        modelBuilder.Entity<VisitorLocation>().Property(s => s.Location).HasColumnType("geography (point)");
        modelBuilder.Entity<VisitorLocation>().HasIndex(s => s.Location).HasMethod("gist");
        modelBuilder.Entity<VisitPlan>().HasOne(p => p.Visitor).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<VisitPlan>().HasIndex(p => new { p.VisitorId, p.Date }).IsUnique();
        modelBuilder.Entity<VisitPlan>().HasIndex(p => new { p.TeamId, p.Date });
        modelBuilder.Entity<PlannedVisit>().HasOne(p => p.Shift).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PlannedVisit>().HasIndex(p => new { p.PlanId, p.CustomerId }).IsUnique();
        modelBuilder.Entity<PlannedVisit>().HasIndex(p => new { p.CustomerId, p.StartedAt, p.Id })
            .HasFilter("\"StartedAt\" IS NOT NULL");
        modelBuilder.Entity<PlannedVisit>().HasIndex(p => new { p.ZoneId, p.Status });
        modelBuilder.Entity<PlannedVisit>().Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        modelBuilder.Entity<PlannedVisit>().Property(p => p.PlannedLocation).HasColumnType("geography (point)");
        modelBuilder.Entity<PlannedVisit>().Property(p => p.CheckInLocation).HasColumnType("geography (point)");
        modelBuilder.Entity<PlannedVisit>().Property(p => p.CheckOutLocation).HasColumnType("geography (point)");
        modelBuilder.Entity<Notification>().HasOne(n => n.Recipient).WithMany().OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Notification>().HasIndex(n => new { n.RecipientId, n.DeduplicationKey }).IsUnique();
        modelBuilder.Entity<Notification>().HasIndex(n => new { n.RecipientId, n.CreatedAt });
        modelBuilder.Entity<Notification>().HasIndex(n => n.CreatedAt).HasFilter("\"SignalAttemptedAt\" IS NULL");
        modelBuilder.Entity<Notification>().Property(n => n.Type).HasConversion<string>().HasMaxLength(32);
        modelBuilder.Entity<ShiftSchedule>().HasOne(s => s.Visitor).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ShiftSchedule>().HasIndex(s => s.StartsAt).HasFilter("\"CancelledAt\" IS NULL");
        modelBuilder.Entity<ShiftSchedule>().HasIndex(s => new { s.VisitorId, s.StartsAt });
        modelBuilder.Entity<ShiftSchedule>().ToTable(t => t.HasCheckConstraint("CK_ShiftSchedule_Duration", "\"EndsAt\" > \"StartsAt\""));
    }
}
