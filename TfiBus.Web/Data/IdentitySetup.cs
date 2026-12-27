using Microsoft.AspNetCore.Identity;

namespace TfiBus.Web.Data;

// The account rules, in one place, so Program.cs and the tests use exactly the same settings.
public static class IdentitySetup
{
    public static void ConfigureOptions(IdentityOptions options)
    {
        // No email confirmation: the app cannot send emails yet (docs/identity-design.md, section 6).
        options.SignIn.RequireConfirmedAccount = false;
        // Matches the "at least 8 characters" rule on the register page. Identity's other default rules
        // (a digit, an upper-case and a lower-case letter, and a symbol) stay on.
        options.Password.RequiredLength = 8;
        options.User.RequireUniqueEmail = true;
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
        // Too many wrong passwords: 5 attempts, then a 5-minute lock (Identity's defaults, written out so
        // they are visible and match the text on the Lockout page).
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    }
}
