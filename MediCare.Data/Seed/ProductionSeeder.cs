using MediCare.Data.Context;
using MediCare.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace MediCare.Data.Seed;

/// <summary>
/// Startup seeding for hosted environments (Production / Staging). Unlike <see cref="IdentitySeeder"/>,
/// it never creates test data or accounts with a known password. Safe to run on every start.
/// </summary>
public static class ProductionSeeder
{
    /// <summary>
    /// Creates the Patient / Doctor / Admin roles if they are missing, and, when an email and password
    /// are given (App Service settings <c>SeedAdmin__Email</c> and <c>SeedAdmin__Password</c>), makes sure
    /// that user exists and is an Admin. An existing user's password is never changed.
    /// </summary>
    public static async Task SeedAsync(IServiceProvider services, string? adminEmail, string? adminPassword)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var role in IdentitySeeder.Roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
                Check(await roleManager.CreateAsync(new IdentityRole(role)));
        }

        if (string.IsNullOrWhiteSpace(adminEmail) || string.IsNullOrWhiteSpace(adminPassword))
            return;

        var admin = await userManager.FindByEmailAsync(adminEmail);
        if (admin == null)
        {
            admin = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
                FullName = "Administrator"
            };
            Check(await userManager.CreateAsync(admin, adminPassword));
        }

        if (!await userManager.IsInRoleAsync(admin, "Admin"))
            Check(await userManager.AddToRoleAsync(admin, "Admin"));
    }

    /// <summary>
    /// Optional demo data for a hosted showcase (setting <c>Seed:DemoData</c>): the default specializations,
    /// the sample doctors and the test patient from <see cref="DbSeeder"/>. Unlike the development seeder,
    /// their password is <paramref name="demoPassword"/> (a secret), never the public dev password, and no
    /// extra admin is created. Safe to run on every start; existing passwords are never changed.
    /// </summary>
    public static async Task SeedDemoDataAsync(IServiceProvider services, string demoPassword)
    {
        if (string.IsNullOrWhiteSpace(demoPassword))
            throw new InvalidOperationException("Demo data needs a password for the demo accounts.");

        await DbSeeder.SeedAsync(services.GetRequiredService<ApplicationDbContext>());

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var accounts = IdentitySeeder.DoctorEmails.Select(e => (Email: e, Role: "Doctor"))
            .Append(("patient.test@medicare.test", "Patient"));

        foreach (var (email, role) in accounts)
        {
            var user = await userManager.FindByEmailAsync(email);
            if (user == null)
                continue;
            if (!await userManager.HasPasswordAsync(user))
                Check(await userManager.AddPasswordAsync(user, demoPassword));
            if (!await userManager.IsInRoleAsync(user, role))
                Check(await userManager.AddToRoleAsync(user, role));
        }
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(
                "Production seeding failed: " + string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
