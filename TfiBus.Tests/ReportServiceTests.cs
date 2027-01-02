using Microsoft.AspNetCore.Identity;
using TfiBus.Web.Data;

namespace TfiBus.Tests;

// Tests the missed-bus report rules against a real in-memory database (IdentityTestDatabase).
// The clock is fixed at 1 July 2026, 08:30 Irish time.
public class ReportServiceTests : IDisposable
{
    private readonly IdentityTestDatabase _db = new IdentityTestDatabase();
    private static readonly DateOnly Today = new DateOnly(2026, 7, 1);

    private async Task<string> CreateUser(string email)
    {
        ApplicationUser user = new ApplicationUser { UserName = email, Email = email };
        Assert.True((await _db.Users.CreateAsync(user, "Ghost-Bus-2026")).Succeeded);
        return user.Id;
    }

    private static ReportInput Valid() => new ReportInput
    {
        RouteShortName = " 27b ",   // lower case and spaces on purpose: they should be tidied
        StopCode = "317",
        ServiceDate = Today,
        DueTime = new TimeOnly(8, 10),
        Notes = "Waited 40 minutes.",
    };

    [Fact]
    public async Task A_valid_report_is_saved_tidied_and_pending()
    {
        string rider = await CreateUser("rider@example.com");

        List<string> errors = await _db.Reports.CreateAsync(rider, Valid());

        Assert.Empty(errors);
        MissedBusReport saved = Assert.Single(await _db.Reports.ListMineAsync(rider));
        Assert.Equal("27B", saved.RouteShortName);
        Assert.Equal(ReportStatus.Pending, saved.Status);
        Assert.Equal(1, await _db.Reports.CountPendingAsync());
    }

    [Theory]
    [InlineData("99X", "317")]    // no such route
    [InlineData("DART", "317")]   // a train route: only buses can be reported
    [InlineData("27B", "99999")]  // no such stop
    public async Task Unknown_routes_and_stops_are_refused(string route, string stop)
    {
        string rider = await CreateUser("rider@example.com");
        ReportInput input = Valid();
        input.RouteShortName = route;
        input.StopCode = stop;

        Assert.NotEmpty(await _db.Reports.CreateAsync(rider, input));
        Assert.Empty(await _db.Reports.ListMineAsync(rider));
    }

    [Fact]
    public void Times_are_checked_in_Irish_time()
    {
        // It is 07:30 UTC but 08:30 in Ireland. 08:15 has passed in Ireland; 08:45 has not.
        ReportInput earlier = Valid();
        earlier.DueTime = new TimeOnly(8, 15);
        ReportInput later = Valid();
        later.DueTime = new TimeOnly(8, 45);

        Assert.Empty(_db.Reports.Validate(earlier));
        Assert.NotEmpty(_db.Reports.Validate(later));
    }

    [Fact]
    public void Reports_older_than_14_days_or_without_a_date_are_refused()
    {
        ReportInput fourteenDays = Valid();
        fourteenDays.ServiceDate = Today.AddDays(-14);
        ReportInput fifteenDays = Valid();
        fifteenDays.ServiceDate = Today.AddDays(-15);
        ReportInput noDate = Valid();
        noDate.ServiceDate = null;

        Assert.Empty(_db.Reports.Validate(fourteenDays));
        Assert.NotEmpty(_db.Reports.Validate(fifteenDays));
        Assert.NotEmpty(_db.Reports.Validate(noDate));
    }

    [Fact]
    public async Task Nobody_can_see_change_or_delete_someone_elses_report()
    {
        string owner = await CreateUser("owner@example.com");
        string other = await CreateUser("other@example.com");
        await _db.Reports.CreateAsync(owner, Valid());
        int reportId = (await _db.Reports.ListMineAsync(owner))[0].Id;

        Assert.Null(await _db.Reports.FindMineAsync(reportId, other));
        Assert.NotEmpty(await _db.Reports.UpdateAsync(reportId, other, Valid()));
        Assert.False(await _db.Reports.DeleteAsync(reportId, other));
        Assert.Empty(await _db.Reports.ListMineAsync(other));

        // The owner's report is untouched.
        Assert.NotNull(await _db.Reports.FindMineAsync(reportId, owner));
    }

    [Fact]
    public async Task Editing_an_approved_report_sends_it_back_for_review()
    {
        string rider = await CreateUser("rider@example.com");
        await _db.Reports.CreateAsync(rider, Valid());
        int reportId = (await _db.Reports.ListMineAsync(rider))[0].Id;
        Assert.Empty(await _db.Reports.ReviewAsync(reportId, ReportStatus.Approved, "Matches the data."));

        ReportInput changed = Valid();
        changed.RouteShortName = "39A";
        Assert.Empty(await _db.Reports.UpdateAsync(reportId, rider, changed));

        MissedBusReport saved = (await _db.Reports.FindMineAsync(reportId, rider))!;
        Assert.Equal("39A", saved.RouteShortName);
        Assert.Equal(ReportStatus.Pending, saved.Status);
        Assert.Null(saved.ReviewedAt);
        Assert.Null(saved.ReviewNote);   // the note was about the old version
    }

    [Fact]
    public async Task Review_saves_a_tidied_note_and_a_new_decision_replaces_it()
    {
        string rider = await CreateUser("rider@example.com");
        await _db.Reports.CreateAsync(rider, Valid());
        int reportId = (await _db.Reports.ListMineAsync(rider))[0].Id;

        Assert.Empty(await _db.Reports.ReviewAsync(reportId, ReportStatus.Rejected, "  Wrong stop number.  "));
        MissedBusReport saved = (await _db.Reports.FindMineAsync(reportId, rider))!;
        Assert.Equal(ReportStatus.Rejected, saved.Status);
        Assert.Equal("Wrong stop number.", saved.ReviewNote);
        Assert.NotNull(saved.ReviewedAt);

        // Approving later without a note removes the old one, so a stale reason is not left behind.
        Assert.Empty(await _db.Reports.ReviewAsync(reportId, ReportStatus.Approved, "   "));
        saved = (await _db.Reports.FindMineAsync(reportId, rider))!;
        Assert.Equal(ReportStatus.Approved, saved.Status);
        Assert.Null(saved.ReviewNote);
    }

    [Fact]
    public async Task Review_refuses_pending_a_long_note_and_a_missing_report()
    {
        string rider = await CreateUser("rider@example.com");
        await _db.Reports.CreateAsync(rider, Valid());
        int reportId = (await _db.Reports.ListMineAsync(rider))[0].Id;

        Assert.NotEmpty(await _db.Reports.ReviewAsync(reportId, ReportStatus.Pending));
        Assert.NotEmpty(await _db.Reports.ReviewAsync(reportId, ReportStatus.Approved,
            new string('x', ReportService.MaxReviewNoteLength + 1)));
        Assert.NotEmpty(await _db.Reports.ReviewAsync(9999, ReportStatus.Approved));

        // Nothing was changed by the refused reviews.
        MissedBusReport saved = (await _db.Reports.FindMineAsync(reportId, rider))!;
        Assert.Equal(ReportStatus.Pending, saved.Status);
        Assert.Null(saved.ReviewNote);
    }

    [Fact]
    public async Task Owner_can_delete_and_admin_list_filters_by_status()
    {
        string rider = await CreateUser("rider@example.com");
        await _db.Reports.CreateAsync(rider, Valid());
        await _db.Reports.CreateAsync(rider, Valid());
        List<MissedBusReport> mine = await _db.Reports.ListMineAsync(rider);
        await _db.Reports.ReviewAsync(mine[0].Id, ReportStatus.Rejected);

        Assert.Single(await _db.Reports.ListForReviewAsync(ReportStatus.Pending));
        Assert.Single(await _db.Reports.ListForReviewAsync(ReportStatus.Rejected));
        Assert.Equal(2, (await _db.Reports.ListForReviewAsync(null)).Count);

        Assert.True(await _db.Reports.DeleteAsync(mine[1].Id, rider));
        Assert.Single(await _db.Reports.ListMineAsync(rider));
    }

    public void Dispose() => _db.Dispose();
}
