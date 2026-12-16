
/*
    IskoCheck's working session for db data, it lets the app retrieve and save
    data through EF Core and keeps track of changes during that session
*/

using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Models;

namespace IskoCheck.Web.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>, IDataProtectionKeyContext
{
    public DbSet<Office> Offices => Set<Office>();
    public DbSet<ServiceWindow> ServiceWindows => Set<ServiceWindow>();
    public DbSet<RepWindowAssignment> RepWindowAssignments => Set<RepWindowAssignment>();
    public DbSet<OfficeStatus> OfficeStatuses => Set<OfficeStatus>();
    public DbSet<QueueReport> QueueReports => Set<QueueReport>();
    public DbSet<Confirmation> Confirmations => Set<Confirmation>();
    public DbSet<Suspension> Suspensions => Set<Suspension>();
    public DbSet<UsageEvent> UsageEvents => Set<UsageEvent>();
    public DbSet<SystemSettings> SystemSettings => Set<SystemSettings>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    // Constructor for AppDbContext that accepts the db settings
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }
    protected AppDbContext(DbContextOptions options)
        : base(options)
    {
    }

    /*
        Domain rules below mirror docs/data-model.md (Tables, Indexes and uniqueness).
        Identity table configuration stays in base.OnModelCreating.
    */
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        // Office and window names remain unique case-insensitively as before.
        if (Database.IsNpgsql())
            builder.HasPostgresExtension("citext");

        builder.Entity<Office>(e =>
        {
            if (Database.IsNpgsql())
                e.Property(x => x.Name).HasColumnType("citext");
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Building).HasMaxLength(120);
            e.Property(x => x.Hours).HasMaxLength(120);
            e.Property(x => x.ContactNumber).HasMaxLength(80);
            e.Property(x => x.Latitude).HasPrecision(9, 6);
            e.Property(x => x.Longitude).HasPrecision(9, 6);
            e.HasIndex(x => x.Name).IsUnique();
        });

        builder.Entity<ServiceWindow>(e =>
        {
            e.HasOne(x => x.Office).WithMany(o => o.Windows).HasForeignKey(x => x.OfficeId);
            if (Database.IsNpgsql())
                e.Property(x => x.Name).HasColumnType("citext");
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.RoleLabel).HasMaxLength(60).IsRequired();
            e.HasIndex(x => new { x.OfficeId, x.Name }).IsUnique();
        });

        builder.Entity<RepWindowAssignment>(e =>
        {
            e.HasKey(x => new { x.UserId, x.ServiceWindowId });
            e.HasOne(x => x.User).WithMany(u => u.RepWindowAssignments).HasForeignKey(x => x.UserId);
            e.HasOne(x => x.ServiceWindow).WithMany().HasForeignKey(x => x.ServiceWindowId);
        });

        builder.Entity<OfficeStatus>(e =>
        {
            e.HasOne(x => x.ServiceWindow).WithMany().HasForeignKey(x => x.ServiceWindowId);
            e.HasOne(x => x.PostedByUser).WithMany().HasForeignKey(x => x.PostedByUserId);
            e.Property(x => x.Note).HasMaxLength(140);
            e.Property(x => x.RoleLabelSnapshot).HasMaxLength(60).IsRequired();
            // Latest status per window: newest first.
            e.HasIndex(x => new { x.ServiceWindowId, x.PostedAtUtc }).IsDescending(false, true);
        });

        builder.Entity<QueueReport>(e =>
        {
            e.HasOne(x => x.ServiceWindow).WithMany().HasForeignKey(x => x.ServiceWindowId);
            // char(64): fixed-length ASCII hex, so non-Unicode.
            e.Property(x => x.DeviceHash).HasMaxLength(64).IsFixedLength().IsUnicode(false).IsRequired();
            e.Property(x => x.StudentHash).HasMaxLength(64);
            e.HasIndex(x => new { x.ServiceWindowId, x.CreatedAtUtc }).IsDescending(false, true);
            e.HasIndex(x => new { x.StudentHash, x.ServiceWindowId, x.CreatedAtUtc });
        });

        builder.Entity<Confirmation>(e =>
        {
            e.HasOne(x => x.ServiceWindow).WithMany().HasForeignKey(x => x.ServiceWindowId);
            e.Property(x => x.DeviceHash).HasMaxLength(64).IsFixedLength().IsUnicode(false).IsRequired();
            // One confirmation per device per window per Manila day.
            e.HasIndex(x => new { x.ServiceWindowId, x.ServiceDate, x.DeviceHash }).IsUnique();
        });

        builder.Entity<Suspension>(e =>
        {
            e.Property(x => x.SourceUrl).HasMaxLength(500).IsRequired();
            e.Property(x => x.Title).HasMaxLength(300).IsRequired();
            e.Property(x => x.ExternalId).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.ExternalId).IsUnique();
        });

        builder.Entity<UsageEvent>(e =>
        {
            e.HasOne(x => x.ServiceWindow).WithMany().HasForeignKey(x => x.ServiceWindowId).IsRequired(false);
            e.Property(x => x.Value).HasMaxLength(20);
            e.Property(x => x.DeviceHash).HasMaxLength(64).IsFixedLength().IsUnicode(false).IsRequired();
            e.HasIndex(x => new { x.Type, x.ServiceDate });
        });

        builder.Entity<SystemSettings>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ServiceDays).HasMaxLength(40).IsRequired()
                .HasDefaultValue(Models.SystemSettings.DefaultServiceDays);
        });
    }
}