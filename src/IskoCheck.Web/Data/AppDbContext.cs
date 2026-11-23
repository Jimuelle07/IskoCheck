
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
    }
}