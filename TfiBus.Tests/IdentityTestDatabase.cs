using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TfiBus.Web.Data;

namespace TfiBus.Tests;

// A real SQLite database that only exists in memory, with the website's real migration and the same
// Identity settings (IdentitySetup.ConfigureOptions). Each test class makes a new one, so tests never
// see each other's accounts.
public sealed class IdentityTestDatabase : IDisposable
{
    // An in-memory SQLite database lives only while its connection is open, so one is kept open.
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _services;
    private readonly IServiceScope _scope;

    public IdentityTestDatabase()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        // The same registrations as Program.cs, minus the cookies and pages.
        ServiceCollection services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        services.AddIdentityCore<ApplicationUser>(IdentitySetup.ConfigureOptions)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        services.AddScoped<UserAdminService>();
        _services = services.BuildServiceProvider();
        _scope = _services.CreateScope();

        // Applying the real migration also checks that it still matches the C# model.
        _scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.Migrate();
    }

    public UserManager<ApplicationUser> Users => _scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    public RoleManager<IdentityRole> Roles => _scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    public UserAdminService UserAdmin => _scope.ServiceProvider.GetRequiredService<UserAdminService>();

    public void Dispose()
    {
        _scope.Dispose();
        _services.Dispose();
        _connection.Dispose();
    }
}
