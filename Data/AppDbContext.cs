using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users { get; set; }
    public DbSet<Customer> Customers { get; set; }
    public DbSet<Zone> Zones { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>().HasIndex(u => u.Username).IsUnique();

        // فعال‌سازی پشتیبانی از قابلیت‌های جغرافیایی PostGIS
        modelBuilder.HasPostgresExtension("postgis");
        
        // تعریف ستون‌های جغرافیایی با نوع Geography
        modelBuilder.Entity<Customer>()
            .Property(c => c.Location)
            .HasColumnType("geography (point)");

        modelBuilder.Entity<Zone>()
            .Property(z => z.Boundary)
            .HasColumnType("geography (polygon)");
    }
}
