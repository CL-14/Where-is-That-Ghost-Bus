using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TfiBus.Web.Data;

namespace TfiBus.Tests;

// Tests the start-up seeder against a real in-memory database (IdentityTestDatabase).
public class IdentitySeederTests : IDisposable
{
    private const string AdminEmail = "admin@example.com";
    private const string GoodPassword = "Ghost-Bus-2026";

    private readonly IdentityTestDatabase _db = new IdentityTestDatabase();
    private readonly ILogger _logger = NullLogger.Instance;

    private UserManager<ApplicationUser> Users => _db.Users;
    private RoleManager<IdentityRole> Roles => _db.Roles;

    private Task Seed(string? email, string? password) =>
        IdentitySeeder.SeedAsync(Roles, Users, email, password, _logger);

    [Fact]
    public async Task Creates_both_roles_and_a_new_admin()
    {
        await Seed(AdminEmail, GoodPassword);

        Assert.True(await Roles.RoleExistsAsync(AppRoles.Admin));
        Assert.True(await Roles.RoleExistsAsync(AppRoles.Contributor));
        ApplicationUser? admin = await Users.FindByEmailAsync(AdminEmail);
        Assert.NotNull(admin);
        Assert.True(await Users.IsInRoleAsync(admin, AppRoles.Admin));
        Assert.True(await Users.CheckPasswordAsync(admin, GoodPassword));
    }

    [Fact]
    public async Task Promotes_an_existing_account_without_changing_its_password()
    {
        // Someone registered on the site first, with their own password.
        ApplicationUser existing = new ApplicationUser { UserName = AdminEmail, Email = AdminEmail };
        await Users.CreateAsync(existing, "Their-Own-Pass1");

        await Seed(AdminEmail, GoodPassword);

        ApplicationUser? admin = await Users.FindByEmailAsync(AdminEmail);
        Assert.NotNull(admin);
        Assert.True(await Users.IsInRoleAsync(admin, AppRoles.Admin));
        Assert.True(await Users.CheckPasswordAsync(admin, "Their-Own-Pass1"));
        Assert.False(await Users.CheckPasswordAsync(admin, GoodPassword));
    }

    [Fact]
    public async Task Without_ADMIN_EMAIL_only_the_roles_are_created()
    {
        await Seed(null, null);

        Assert.True(await Roles.RoleExistsAsync(AppRoles.Admin));
        Assert.Empty(Users.Users);
    }

    [Fact]
    public async Task A_password_that_breaks_the_rules_creates_no_account_and_does_not_throw()
    {
        // No exception: the site must still start (see the comment in IdentitySeeder).
        await Seed(AdminEmail, "weak");

        Assert.Null(await Users.FindByEmailAsync(AdminEmail));
    }

    [Fact]
    public async Task Running_twice_changes_nothing_the_second_time()
    {
        await Seed(AdminEmail, GoodPassword);
        await Seed(AdminEmail, GoodPassword);

        Assert.Equal(2, Roles.Roles.Count());
        Assert.Single(Users.Users);
        ApplicationUser? admin = await Users.FindByEmailAsync(AdminEmail);
        Assert.NotNull(admin);
        Assert.Single(await Users.GetRolesAsync(admin));
    }

    public void Dispose() => _db.Dispose();
}
