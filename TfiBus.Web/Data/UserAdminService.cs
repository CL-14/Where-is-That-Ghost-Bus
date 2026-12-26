using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace TfiBus.Web.Data;

// One row of the admin's user list.
public record UserSummary(string Id, string Email, string Role, string Status);

// Everything the admin pages can do to accounts: list, create, change role, deactivate, reactivate.
// The rules live here, not in the pages, so they are enforced however they are called and can be tested.
// Every method returns an IdentityResult: Succeeded, or Failed with messages to show on the page.
public class UserAdminService(UserManager<ApplicationUser> userManager)
{
    // Identity has no "disabled" flag, so a deactivated account is locked until this date
    // (docs/identity-design.md, section 7). A fixed date rather than DateTimeOffset.MaxValue, which can
    // cause an overflow inside Identity (dotnet/aspnetcore#60181). Anything locked past the year 2200 is
    // treated as deactivated; shorter locks come from too many wrong passwords.
    public static readonly DateTimeOffset DeactivatedUntil = new DateTimeOffset(2200, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public const string StatusActive = "Active";
    public const string StatusLocked = "Locked (wrong passwords)";
    public const string StatusDeactivated = "Deactivated";

    public static string StatusOf(ApplicationUser user, DateTimeOffset now)
    {
        if (user.LockoutEnd is null || user.LockoutEnd <= now)
        {
            return StatusActive;
        }
        return user.LockoutEnd >= DeactivatedUntil ? StatusDeactivated : StatusLocked;
    }

    public async Task<List<UserSummary>> ListAsync()
    {
        List<ApplicationUser> users = await userManager.Users.OrderBy(user => user.Email).ToListAsync();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        List<UserSummary> summaries = new List<UserSummary>();
        foreach (ApplicationUser user in users)
        {
            summaries.Add(new UserSummary(user.Id, user.Email ?? "", await RoleOfAsync(user), StatusOf(user, now)));
        }
        return summaries;
    }

    public Task<ApplicationUser?> FindAsync(string userId) => userManager.FindByIdAsync(userId);

    // Each account has one role. "(none)" only for accounts made before roles existed.
    public async Task<string> RoleOfAsync(ApplicationUser user)
    {
        IList<string> roles = await userManager.GetRolesAsync(user);
        return roles.FirstOrDefault() ?? "(none)";
    }

    public async Task<IdentityResult> CreateAsync(string email, string password, string role)
    {
        if (!AppRoles.All.Contains(role))
        {
            return Failed($"Unknown role '{role}'.");
        }

        ApplicationUser user = new ApplicationUser { UserName = email, Email = email };
        // Checks the password rules and that the email is not already used, then saves the account.
        IdentityResult created = await userManager.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            return created;
        }
        return await userManager.AddToRoleAsync(user, role);
    }

    // currentAdminId: the admin making the change, who may not demote themselves (they would lose
    // access to this page, and if they were the only admin nobody could undo it).
    public async Task<IdentityResult> SetRoleAsync(string userId, string role, string currentAdminId)
    {
        if (!AppRoles.All.Contains(role))
        {
            return Failed($"Unknown role '{role}'.");
        }
        if (userId == currentAdminId && role != AppRoles.Admin)
        {
            return Failed("You cannot remove the Admin role from your own account.");
        }

        ApplicationUser? user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return Failed("This account no longer exists.");
        }

        // Replace whatever role the account had. Changing roles also changes the account's security
        // stamp, so the user's open sessions pick up the new role within 30 minutes.
        IList<string> current = await userManager.GetRolesAsync(user);
        if (current.Count == 1 && current[0] == role)
        {
            return IdentityResult.Success;
        }
        IdentityResult removed = await userManager.RemoveFromRolesAsync(user, current);
        if (!removed.Succeeded)
        {
            return removed;
        }
        return await userManager.AddToRoleAsync(user, role);
    }

    public async Task<IdentityResult> DeactivateAsync(string userId, string currentAdminId)
    {
        if (userId == currentAdminId)
        {
            return Failed("You cannot deactivate your own account.");
        }

        ApplicationUser? user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return Failed("This account no longer exists.");
        }

        // 1. Lockout must be switched on for the account, or the lock date below is ignored.
        IdentityResult result = await userManager.SetLockoutEnabledAsync(user, true);
        // 2. Locked "until 2200": logging in is refused and the Lockout page is shown.
        if (result.Succeeded)
        {
            result = await userManager.SetLockoutEndDateAsync(user, DeactivatedUntil);
        }
        // 3. A new security stamp ends sessions that are already open, at their next check (within 30 minutes).
        if (result.Succeeded)
        {
            result = await userManager.UpdateSecurityStampAsync(user);
        }
        return result;
    }

    public async Task<IdentityResult> ReactivateAsync(string userId)
    {
        ApplicationUser? user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return Failed("This account no longer exists.");
        }

        // No lock date means not locked. The wrong-password counter starts again from zero.
        IdentityResult result = await userManager.SetLockoutEndDateAsync(user, null);
        if (result.Succeeded)
        {
            result = await userManager.ResetAccessFailedCountAsync(user);
        }
        return result;
    }

    private static IdentityResult Failed(string message) =>
        IdentityResult.Failed(new IdentityError { Description = message });
}
