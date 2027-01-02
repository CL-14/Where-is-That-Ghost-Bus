using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TfiBus.Core;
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
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();   // the temporary-password reset needs a token, as in Program.cs
        // The token provider signs its tokens with Data Protection; in a test the keys stay in memory.
        services.AddDataProtection();
        services.AddScoped<UserAdminService>();
        // For ReportService: a few stops and routes instead of the real files, and a fixed clock.
        services.AddSingleton(SampleStops());
        services.AddSingleton(SampleRoutes());
        services.AddSingleton<TimeProvider>(Clock);
        services.AddScoped<ReportService>();
        _services = services.BuildServiceProvider();
        _scope = _services.CreateScope();

        // Applying the real migration also checks that it still matches the C# model.
        _scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.Migrate();
    }

    public UserManager<ApplicationUser> Users => _scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    public RoleManager<IdentityRole> Roles => _scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    // "Now" for the tests: 1 July 2026, 07:30 UTC, which is 08:30 in Ireland (summer time, UTC+1).
    public FixedClock Clock { get; } = new FixedClock(new DateTimeOffset(2026, 7, 1, 7, 30, 0, TimeSpan.Zero));

    public ReportService Reports => _scope.ServiceProvider.GetRequiredService<ReportService>();

    public UserAdminService UserAdmin => _scope.ServiceProvider.GetRequiredService<UserAdminService>();

    private static Dictionary<string, Stop> SampleStops() => new Dictionary<string, Stop>
    {
        ["317"] = new Stop { StopCode = "317", StopName = "Westmoreland Street" },
        ["1358"] = new Stop { StopCode = "1358", StopName = "Merrion Square" },
    };

    private static Dictionary<string, RouteInfo> SampleRoutes() => new Dictionary<string, RouteInfo>
    {
        ["r27b"] = new RouteInfo { RouteId = "r27b", ShortName = "27B", RouteType = 3 },
        ["r39a"] = new RouteInfo { RouteId = "r39a", ShortName = "39A", RouteType = 3 },
        ["dart"] = new RouteInfo { RouteId = "dart", ShortName = "DART", RouteType = 2 },   // a train, not a bus
    };

    public void Dispose()
    {
        _scope.Dispose();
        _services.Dispose();
        _connection.Dispose();
    }
}

// A clock that always says the same time, so tests about "today" and "in the future" never depend on
// when they are run. TimeProvider is .NET's built-in clock class; the website uses TimeProvider.System.
public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
