
/*
    IskoCheck's working session for db data, it lets the app retrieve and save
    data through EF Core and keeps track of changes during that session
*/

using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Models;

namespace IskoCheck.Web.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public DbSet<Suspension> Suspensions => Set<Suspension>();
    public DbSet<SystemSettings> SystemSettings => Set<SystemSettings>();

    // Constructor for AppDbContext that accepts the db settings
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    /*
        Creates the model that EF Core will understand and work with.
        Currently inherits from the IdentityDBContext on how to create that model,
        can be overridden to add new rules in future cases.
        
    */
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<RepWindowAssignment>()
            .HasKey(x => new { x.UserId, x.ServiceWindowId });

        builder.Entity<Suspension>(e =>
        {
            e.Property(x => x.SourceUrl).HasMaxLength(500).IsRequired();
            e.Property(x => x.Title).HasMaxLength(300).IsRequired();
            e.Property(x => x.ExternalId).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.ExternalId).IsUnique();
        });

        builder.Entity<SystemSettings>()
            .Property(x => x.Id).ValueGeneratedNever();
    }
}