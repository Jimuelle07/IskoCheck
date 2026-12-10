/*
    Inserts the data the app needs before anyone can sign in: the two role rows,
    the single SystemSettings row, the demo offices and windows (Development
    only) and the bootstrap admin from user-secrets. Safe to run on every
    startup; it never overwrites or duplicates existing rows.
*/

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using IskoCheck.Web.Models;

namespace IskoCheck.Web.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var config = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DbSeeder));
        var db = services.GetRequiredService<AppDbContext>();
        var env = services.GetRequiredService<IHostEnvironment>();

        foreach (var role in new[] { Roles.Admin, Roles.OfficeRep })
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
        }

        if (!await db.SystemSettings.AnyAsync())
        {
            db.SystemSettings.Add(new SystemSettings
            {
                Id = 1,
                StalenessThresholdMinutes = 240,
                ServiceHoursStart = new TimeOnly(8, 0),
                ServiceHoursEnd = new TimeOnly(17, 0)
            });
            await db.SaveChangesAsync();
        }

        // Coordinates are UNVERIFIED until checked on campus (#59); an admin corrects them with the
        // pin tool (FR-019). Registrar: Main Building South Wing, ground floor (pup.edu.ph registrar
        // contact page), at the wing's OpenStreetMap centroid (relation 6752506). Cashier: no source
        // gives its location yet (data/pup-main-offices.json), so its value is still a placeholder.
        if (env.IsDevelopment() && !await db.Offices.AnyAsync())
        {
            db.Offices.AddRange(
                new Office
                {
                    Name = "Office of the University Registrar",
                    Kind = OfficeKind.Registrar,
                    Building = "PUP Main Building",
                    Latitude = 14.596599m,
                    Longitude = 121.010660m,
                    IsActive = true,
                    SortOrder = 1,
                    Windows =
                    {
                        new ServiceWindow { Name = "Window 1 – Records Request", RoleLabel = "Registrar window rep", IsActive = true, SortOrder = 1 },
                        new ServiceWindow { Name = "Window 2 – Certification & Dry Seal", RoleLabel = "Registrar window rep", IsActive = true, SortOrder = 2 }
                    }
                },
                new Office
                {
                    Name = "Office of the University Cashier",
                    Kind = OfficeKind.Cashier,
                    Building = "PUP Main Building",
                    Latitude = 14.597700m,
                    Longitude = 121.011000m,
                    IsActive = true,
                    SortOrder = 2,
                    Windows =
                    {
                        new ServiceWindow { Name = "Window 1 – Payments Assessment", RoleLabel = "Cashier window rep", IsActive = true, SortOrder = 1 },
                        new ServiceWindow { Name = "Window 2 – Clearance", RoleLabel = "Cashier window rep", IsActive = true, SortOrder = 2 }
                    }
                });
            await db.SaveChangesAsync();
        }

        // Checking the role, not the email, so a renamed or replaced admin still counts.
        if ((await userManager.GetUsersInRoleAsync(Roles.Admin)).Count > 0)
            return;

        var email = config["Seed:AdminEmail"];
        var password = config["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Seed admin skipped: Seed:AdminEmail/Seed:AdminPassword not set");
            return;
        }

        var admin = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            IsActive = true
        };

        var result = await userManager.CreateAsync(admin, password);
        if (result.Succeeded)
            result = await userManager.AddToRoleAsync(admin, Roles.Admin);

        // Log only the error descriptions; they never contain the password.
        if (!result.Succeeded)
            logger.LogWarning("Seed admin not created: {Errors}",
                string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
