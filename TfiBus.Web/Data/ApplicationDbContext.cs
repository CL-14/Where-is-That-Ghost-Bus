using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace TfiBus.Web.Data;

// The website's own database (app.db), handled by Entity Framework Core (EF Core).
// IdentityDbContext adds the Identity tables (AspNetUsers, AspNetRoles, ...); MissedBusReports is ours.
//
// This is a different database from collector.db on purpose: the collector's data is only ever read
// by the website, with plain SQL, so nothing done here can damage it (docs/identity-design.md, section 4).
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    // The contributors' missed-bus reports: one row per report.
    public DbSet<MissedBusReport> MissedBusReports => Set<MissedBusReport>();

    // Fine-tunes the tables EF Core creates from the classes. Changes here need a new migration.
    protected override void OnModelCreating(ModelBuilder builder)
    {
        // The Identity tables are set up first by the base class.
        base.OnModelCreating(builder);

        builder.Entity<MissedBusReport>(report =>
        {
            // Text limits, so the database refuses oversized values even if a form check were missed.
            report.Property(r => r.RouteShortName).HasMaxLength(20).IsRequired();
            report.Property(r => r.StopCode).HasMaxLength(20).IsRequired();
            report.Property(r => r.Notes).HasMaxLength(500);
            report.Property(r => r.ReviewNote).HasMaxLength(500);

            // Save the status as its name ("Pending") instead of a number (0).
            report.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);

            // Each report belongs to one account. If an account were ever deleted, its reports go too.
            report.HasOne(r => r.User).WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);

            // The admin's list is filtered by status, and "my reports" by user, so both get an index.
            report.HasIndex(r => r.Status);
            report.HasIndex(r => r.UserId);
        });
    }
}
