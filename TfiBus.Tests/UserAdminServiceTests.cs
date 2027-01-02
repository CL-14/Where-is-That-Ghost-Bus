using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using TfiBus.Web.Data;

namespace TfiBus.Tests;

// Tests the admin's account rules against a real in-memory database (IdentityTestDatabase).
public class UserAdminServiceTests : IDisposable
{
    private const string Password = "Ghost-Bus-2026";

    private readonly IdentityTestDatabase _db = new IdentityTestDatabase();

    // An admin (the one "making" the changes) and a contributor (the one being changed).
    private async Task<(string AdminId, string ContributorId)> CreateAdminAndContributor()
    {
        await IdentitySeeder.SeedAsync(_db.Roles, _db.Users, null, null, NullLogger.Instance);
        Assert.True((await _db.UserAdmin.CreateAsync("admin@example.com", Password, AppRoles.Admin)).Succeeded);
        Assert.True((await _db.UserAdmin.CreateAsync("rider@example.com", Password, AppRoles.Contributor)).Succeeded);
        ApplicationUser admin = (await _db.Users.FindByEmailAsync("admin@example.com"))!;
        ApplicationUser rider = (await _db.Users.FindByEmailAsync("rider@example.com"))!;
        return (admin.Id, rider.Id);
    }

    [Fact]
    public async Task Create_gives_the_chosen_role_and_list_shows_it()
    {
        await CreateAdminAndContributor();

        List<UserSummary> list = await _db.UserAdmin.ListAsync();

        Assert.Equal(2, list.Count);
        UserSummary rider = list.Single(user => user.Email == "rider@example.com");
        Assert.Equal(AppRoles.Contributor, rider.Role);
        Assert.Equal(UserAdminService.StatusActive, rider.Status);
    }

    [Fact]
    public async Task Create_refuses_an_unknown_role_and_a_weak_password()
    {
        await IdentitySeeder.SeedAsync(_db.Roles, _db.Users, null, null, NullLogger.Instance);

        Assert.False((await _db.UserAdmin.CreateAsync("a@example.com", Password, "SuperUser")).Succeeded);
        Assert.False((await _db.UserAdmin.CreateAsync("b@example.com", "weak", AppRoles.Contributor)).Succeeded);
        Assert.Empty(await _db.UserAdmin.ListAsync());
    }

    [Fact]
    public async Task Deactivated_account_cannot_log_in_until_reactivated()
    {
        (string adminId, string riderId) = await CreateAdminAndContributor();
        ApplicationUser rider = (await _db.Users.FindByIdAsync(riderId))!;
        string stampBefore = rider.SecurityStamp!;

        Assert.True((await _db.UserAdmin.DeactivateAsync(riderId, adminId)).Succeeded);

        rider = (await _db.Users.FindByIdAsync(riderId))!;
        Assert.True(await _db.Users.IsLockedOutAsync(rider));
        Assert.Equal(UserAdminService.StatusDeactivated, UserAdminService.StatusOf(rider, DateTimeOffset.UtcNow));
        // A new stamp is what ends the rider's open sessions.
        Assert.NotEqual(stampBefore, rider.SecurityStamp);

        Assert.True((await _db.UserAdmin.ReactivateAsync(riderId)).Succeeded);

        rider = (await _db.Users.FindByIdAsync(riderId))!;
        Assert.False(await _db.Users.IsLockedOutAsync(rider));
        Assert.Equal(UserAdminService.StatusActive, UserAdminService.StatusOf(rider, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task Admin_cannot_deactivate_or_demote_their_own_account()
    {
        (string adminId, string _) = await CreateAdminAndContributor();

        Assert.False((await _db.UserAdmin.DeactivateAsync(adminId, adminId)).Succeeded);
        Assert.False((await _db.UserAdmin.SetRoleAsync(adminId, AppRoles.Contributor, adminId)).Succeeded);

        ApplicationUser admin = (await _db.Users.FindByIdAsync(adminId))!;
        Assert.False(await _db.Users.IsLockedOutAsync(admin));
        Assert.True(await _db.Users.IsInRoleAsync(admin, AppRoles.Admin));
    }

    [Fact]
    public async Task Changing_role_replaces_the_old_one()
    {
        (string adminId, string riderId) = await CreateAdminAndContributor();

        Assert.True((await _db.UserAdmin.SetRoleAsync(riderId, AppRoles.Admin, adminId)).Succeeded);

        ApplicationUser rider = (await _db.Users.FindByIdAsync(riderId))!;
        Assert.Equal([AppRoles.Admin], await _db.Users.GetRolesAsync(rider));
    }

    [Fact]
    public async Task Temporary_password_replaces_the_old_one_and_unlocks_wrong_password_locks()
    {
        (string adminId, string riderId) = await CreateAdminAndContributor();
        ApplicationUser rider = (await _db.Users.FindByIdAsync(riderId))!;
        string stampBefore = rider.SecurityStamp!;
        // Five wrong passwords lock the account for 5 minutes, as on the login page.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            await _db.Users.AccessFailedAsync(rider);
        }
        Assert.True(await _db.Users.IsLockedOutAsync(rider));

        Assert.True((await _db.UserAdmin.SetTemporaryPasswordAsync(riderId, "Temp-Pass-2026", adminId)).Succeeded);

        rider = (await _db.Users.FindByIdAsync(riderId))!;
        Assert.True(await _db.Users.CheckPasswordAsync(rider, "Temp-Pass-2026"));
        Assert.False(await _db.Users.CheckPasswordAsync(rider, Password));
        Assert.False(await _db.Users.IsLockedOutAsync(rider));
        Assert.NotEqual(stampBefore, rider.SecurityStamp);   // ends sessions that used the old password
    }

    [Fact]
    public async Task Temporary_password_keeps_deactivation_and_refuses_weak_or_own()
    {
        (string adminId, string riderId) = await CreateAdminAndContributor();
        Assert.True((await _db.UserAdmin.DeactivateAsync(riderId, adminId)).Succeeded);

        // A weak password is refused and the old one still works.
        Assert.False((await _db.UserAdmin.SetTemporaryPasswordAsync(riderId, "weak", adminId)).Succeeded);
        ApplicationUser rider = (await _db.Users.FindByIdAsync(riderId))!;
        Assert.True(await _db.Users.CheckPasswordAsync(rider, Password));

        // A good one is set, but the account stays deactivated: unlocking it is a separate decision.
        Assert.True((await _db.UserAdmin.SetTemporaryPasswordAsync(riderId, "Temp-Pass-2026", adminId)).Succeeded);
        rider = (await _db.Users.FindByIdAsync(riderId))!;
        Assert.Equal(UserAdminService.StatusDeactivated, UserAdminService.StatusOf(rider, DateTimeOffset.UtcNow));

        // The admin's own account is refused here (they use Change password).
        Assert.False((await _db.UserAdmin.SetTemporaryPasswordAsync(adminId, "Temp-Pass-2026", adminId)).Succeeded);
    }

    [Fact]
    public void A_short_lock_from_wrong_passwords_is_not_shown_as_deactivated()
    {
        DateTimeOffset now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        ApplicationUser user = new ApplicationUser { LockoutEnd = now.AddMinutes(5) };

        Assert.Equal(UserAdminService.StatusLocked, UserAdminService.StatusOf(user, now));
        user.LockoutEnd = now.AddMinutes(-1);
        Assert.Equal(UserAdminService.StatusActive, UserAdminService.StatusOf(user, now));
    }

    public void Dispose() => _db.Dispose();
}
