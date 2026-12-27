using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TfiBus.Web.Components;
using TfiBus.Web.Components.Account;
using TfiBus.Web.Data;
using TfiBus.Core;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// The path comes from configuration, so the same code works on your laptop and on boxy.
string dbPath = builder.Configuration["Collector:DatabasePath"] ?? "collector.db";
builder.Services.AddSingleton(new CollectorReader(dbPath));

// The static schedule files are loaded once when the site starts and shared by every page.
string stopsPath = builder.Configuration["Gtfs:StopsPath"] ?? "GTFS_Realtime/stops.txt";
builder.Services.AddSingleton(BusLogic.BuildStopLookup(stopsPath));

string routesPath = builder.Configuration["Gtfs:RoutesPath"] ?? "GTFS_Realtime/routes.txt";
builder.Services.AddSingleton(BusLogic.LoadRoutes(routesPath));

// An in-memory cache (IMemoryCache): pages can keep a result for a while instead of asking the
// database again. The Reliability page uses it, because its figures only change once a day.
builder.Services.AddMemoryCache();

// Blazor: pages are rendered on the server and kept interactive over a live connection.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// ---- Contributor accounts (ASP.NET Core Identity). Design: docs/identity-design.md ----

// The website's own database, app.db (separate from the collector's database). On the server the path
// comes from docker-compose.yml, so the file sits in the backed-up /data folder.
string appDbConnection = builder.Configuration.GetConnectionString("AppDb") ?? "Data Source=app.db";
builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(appDbConnection));

// Identity's login cookie. AddIdentityCookies registers the cookie that remembers a logged-in user.
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();

// Session expiry: a login ends after this many minutes without any request. "Sliding" means every visit
// (after half the time has passed) starts the countdown again, so active users are not logged out.
// The default is 30 minutes; Auth__SessionMinutes=1 in the environment makes it easy to show in a demo.
int sessionMinutes = builder.Configuration.GetValue<int?>("Auth:SessionMinutes") ?? 30;
builder.Services.ConfigureApplicationCookie(options =>
{
    options.ExpireTimeSpan = TimeSpan.FromMinutes(sessionMinutes);
    options.SlidingExpiration = true;
});

// The login cookie is encrypted with keys (ASP.NET Core "Data Protection"). By default, inside Docker
// those keys only live in memory, so every restart or deployment would log everyone out. When a folder
// is configured (in Docker: /appdata/keys), the keys are saved there and survive. On Linux they are stored
// unencrypted, protected by the folder's file permissions; the folder is never committed or backed up.
string? keysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(keysPath))
{
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
        // A fixed name, so keys stay valid even if the app's folder inside the container changes.
        .SetApplicationName("TfiBus.Web");
}

// The Identity services themselves: UserManager (create and change accounts), SignInManager
// (log in and out), and EF Core as the place where accounts are stored.
// The rules themselves (password length, unique emails, ...) are in Data/IdentitySetup.cs, shared with the tests.
// AddRoles adds RoleManager and the Admin/Contributor roles (Data/AppRoles.cs).
builder.Services.AddIdentityCore<ApplicationUser>(IdentitySetup.ConfigureOptions)
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

// Lets Blazor pages know who is logged in (the [Authorize] attribute, <AuthorizeView> in the menu).
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();
// The admin pages' account rules (list, create, change role, deactivate): Data/UserAdminService.cs.
// Scoped like UserManager, which it uses: one instance per request.
builder.Services.AddScoped<UserAdminService>();
// Missed-bus reports (Data/ReportService.cs). TimeProvider is .NET's replaceable clock: the site uses the
// real time, and the tests pass in a fixed one.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ReportService>();

WebApplication app = builder.Build();

// Says where app.db is, so a wrong path or a folder the app cannot write to is easy to spot in the logs.
string appDbFile = new SqliteConnectionStringBuilder(appDbConnection).DataSource;
app.Logger.LogInformation("Website database (app.db): {Path}", Path.GetFullPath(appDbFile));

// Creates app.db, or updates its tables, by applying any migrations that have not run yet. Doing it at
// start-up means a deployment needs no extra command. A scope is needed because the database context and
// the user and role managers are "scoped" services: normally one set is created per request.
using (IServiceScope scope = app.Services.CreateScope())
{
    ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    db.Database.Migrate();

    // Creates the two roles and makes the account in ADMIN_EMAIL an Admin (Data/IdentitySeeder.cs).
    // Both values come from the environment (.env on the server); they are never in the repository.
    await IdentitySeeder.SeedAsync(
        scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>(),
        scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
        builder.Configuration["ADMIN_EMAIL"],
        builder.Configuration["ADMIN_PASSWORD"],
        app.Logger);
}

// Outside development, an unexpected error shows the friendly /Error page instead of details.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// No UseHttpsRedirection or UseHsts here, on purpose: in production, Cloudflare handles HTTPS and
// passes requests to this app over plain HTTP inside Docker (http://web:8080). The app never sees an
// HTTPS request, so both would do nothing except log "Failed to determine the https port" warnings.

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// The log-out endpoint used by the menu (Components/Account/IdentityEndpoints.cs).
app.MapAccountEndpoints();

app.Run();
