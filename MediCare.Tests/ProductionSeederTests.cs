using MediCare.Data.Context;
using MediCare.Data.Entities;
using MediCare.Data.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCare.Tests;

public class ProductionSeederTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ServiceProvider _provider;

    public ProductionSeederTests()
    {
        _connection.Open();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite(_connection));
        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequireUppercase = false;
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        _provider = services.BuildServiceProvider();

        using var scope = _provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreated();
    }

    [Fact]
    public async Task Creates_roles_without_admin_when_no_settings()
    {
        using var scope = _provider.CreateScope();
        await ProductionSeeder.SeedAsync(scope.ServiceProvider, null, null);

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in IdentitySeeder.Roles)
            Assert.True(await roles.RoleExistsAsync(role));
        Assert.Empty(scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().Users);
    }

    [Fact]
    public async Task Creates_admin_once_and_is_safe_to_rerun()
    {
        using (var scope = _provider.CreateScope())
            await ProductionSeeder.SeedAsync(scope.ServiceProvider, "boss@clinic.test", "secret123");
        using (var scope = _provider.CreateScope())
            await ProductionSeeder.SeedAsync(scope.ServiceProvider, "boss@clinic.test", "different456");

        using var check = _provider.CreateScope();
        var users = check.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await users.FindByEmailAsync("boss@clinic.test");
        Assert.NotNull(admin);
        Assert.True(await users.IsInRoleAsync(admin, "Admin"));
        Assert.True(await users.CheckPasswordAsync(admin, "secret123")); // password not overwritten
    }

    [Fact]
    public async Task Demo_data_uses_given_password_and_is_safe_to_rerun()
    {
        using (var scope = _provider.CreateScope())
        {
            await ProductionSeeder.SeedAsync(scope.ServiceProvider, null, null);
            await ProductionSeeder.SeedDemoDataAsync(scope.ServiceProvider, "demo-pass-1");
        }
        using (var scope = _provider.CreateScope())
            await ProductionSeeder.SeedDemoDataAsync(scope.ServiceProvider, "other-pass-2");

        using var check = _provider.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = check.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        Assert.Equal(4, await db.DoctorProfiles.CountAsync());
        Assert.Equal(4 * 5, await db.AvailabilitySlots.CountAsync()); // Sun–Thu for each demo doctor, not doubled on rerun
        Assert.NotEmpty(db.Specializations);

        var doctor = await users.FindByEmailAsync(IdentitySeeder.DoctorEmails[0]);
        Assert.NotNull(doctor);
        Assert.True(await users.IsInRoleAsync(doctor, "Doctor"));
        Assert.True(await users.CheckPasswordAsync(doctor, "demo-pass-1"));
        Assert.False(await users.CheckPasswordAsync(doctor, IdentitySeeder.DevPassword));

        var patient = await users.FindByEmailAsync("patient.test@medicare.test");
        Assert.True(await users.IsInRoleAsync(patient!, "Patient"));
        Assert.Null(await users.FindByEmailAsync(IdentitySeeder.AdminEmail)); // no dev admin with a public password
    }

    [Fact]
    public async Task Demo_data_fills_missing_specializations_when_the_list_is_not_empty()
    {
        // Live-site case: the admin added "Test" before the demo data ran, so the defaults were skipped.
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Specializations.Add(new Specialization { Name = "Test" });
            db.Specializations.Add(new Specialization { Name = "cardiology", IsActive = false });
            await db.SaveChangesAsync();
            await ProductionSeeder.SeedAsync(scope.ServiceProvider, null, null);
            await ProductionSeeder.SeedDemoDataAsync(scope.ServiceProvider, "demo-pass-1");
        }
        using (var scope = _provider.CreateScope())
            await ProductionSeeder.SeedDemoDataAsync(scope.ServiceProvider, "demo-pass-1");

        using var check = _provider.CreateScope();
        var names = await check.ServiceProvider.GetRequiredService<ApplicationDbContext>().Specializations.ToListAsync();

        Assert.Contains(names, s => s.Name == "Test");
        Assert.Contains(names, s => s.Name == "Dermatology");
        Assert.Contains(names, s => s.Name == "Urology");
        Assert.Single(names, s => s.Name.Equals("Cardiology", StringComparison.OrdinalIgnoreCase)); // no duplicate
        Assert.False(names.Single(s => s.Name == "cardiology").IsActive);                           // hidden stays hidden
        Assert.Equal(names.Count, names.Select(s => s.Name.ToLowerInvariant()).Distinct().Count()); // rerun adds nothing
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }
}
