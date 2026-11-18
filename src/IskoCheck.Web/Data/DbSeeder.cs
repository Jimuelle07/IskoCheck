/*
    Inserts the data the app needs before anyone can sign in: the two role rows
    and the bootstrap admin from user-secrets. Safe to run on every startup;
    it never overwrites or duplicates existing rows.
*/

using Microsoft.AspNetCore.Identity;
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

        foreach (var role in new[] { Roles.Admin, Roles.OfficeRep })
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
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
