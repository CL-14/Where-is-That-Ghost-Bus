using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using TfiBus.Core;

namespace TfiBus.Web.Data;

// What a contributor types into the report form. The attributes are the first, simple checks
// (shown next to each field); ReportService.Validate does the ones that need the timetable data.
public class ReportInput
{
    [Required(ErrorMessage = "Enter the route, as shown on the bus (for example 27B).")]
    [StringLength(20)]
    public string RouteShortName { get; set; } = "";

    [Required(ErrorMessage = "Enter the stop number from the pole (for example 317).")]
    [StringLength(20)]
    public string StopCode { get; set; } = "";

    [Required(ErrorMessage = "Enter the day.")]
    public DateOnly? ServiceDate { get; set; }

    [Required(ErrorMessage = "Enter the time the bus was due.")]
    public TimeOnly? DueTime { get; set; }

    [StringLength(500, ErrorMessage = "Notes can be at most 500 characters.")]
    public string? Notes { get; set; }
}

// Everything that can be done with missed-bus reports (GitHub issue #31):
// contributors create, view, edit and delete their OWN reports; the admin approves or rejects any report.
// Every method that touches one report checks who owns it here, on the server, so changing the number
// in the address bar cannot open or change someone else's report.
public class ReportService(
    ApplicationDbContext db,
    Dictionary<string, Stop> stopsByCode,
    Dictionary<string, RouteInfo> routesById,
    TimeProvider clock)
{
    // How far back a report may go. The same 14 days as the reliability figures, so reports can be
    // compared with them.
    public const int MaxDaysBack = 14;

    // The bus routes' short names (route type 3), in capitals, e.g. "27B". Also used for the form's suggestions.
    public SortedSet<string> BusRouteNames { get; } = new SortedSet<string>(
        routesById.Values.Where(route => route.RouteType == 3 && route.ShortName != "")
                         .Select(route => route.ShortName.ToUpperInvariant()));

    public string StopNameFor(string stopCode) =>
        stopsByCode.TryGetValue(stopCode, out Stop? stop) ? stop.StopName : "(unknown stop)";

    // The checks that need real data. Returns the problems found; an empty list means the report is valid.
    public List<string> Validate(ReportInput input)
    {
        List<string> errors = new List<string>();

        if (!BusRouteNames.Contains(input.RouteShortName.Trim().ToUpperInvariant()))
        {
            errors.Add($"There is no bus route '{input.RouteShortName.Trim()}' in the timetable.");
        }
        if (!stopsByCode.ContainsKey(input.StopCode.Trim()))
        {
            errors.Add($"There is no stop number {input.StopCode.Trim()} in the timetable.");
        }

        // Dates and times are what the contributor saw, in Irish time.
        DateTime irishNow = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), IrishTime.Zone).DateTime;
        DateOnly today = DateOnly.FromDateTime(irishNow);
        if (input.ServiceDate is null || input.DueTime is null)
        {
            // Normally caught by the form already; checked again so the service is safe on its own.
            errors.Add("Enter the day and the time the bus was due.");
        }
        else if (input.ServiceDate is DateOnly date && input.DueTime is TimeOnly time)
        {
            if (date.ToDateTime(time) > irishNow)
            {
                errors.Add("That time has not happened yet: a bus can only be reported once it is due.");
            }
            else if (date < today.AddDays(-MaxDaysBack))
            {
                errors.Add($"Reports can go back at most {MaxDaysBack} days.");
            }
        }
        return errors;
    }

    // Contributor: create a report. Returns the problems, or an empty list when it was saved.
    public async Task<List<string>> CreateAsync(string userId, ReportInput input)
    {
        List<string> errors = Validate(input);
        if (errors.Count > 0)
        {
            return errors;
        }

        DateTimeOffset now = clock.GetUtcNow();
        MissedBusReport report = new MissedBusReport
        {
            UserId = userId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        CopyInput(input, report);
        db.MissedBusReports.Add(report);
        // SaveChangesAsync turns the change into an INSERT and runs it.
        await db.SaveChangesAsync();
        return errors;
    }

    // Contributor: their own reports, newest first. (Ordered by Id because SQLite cannot sort
    // DateTimeOffset columns; a higher Id always means a newer report.)
    public Task<List<MissedBusReport>> ListMineAsync(string userId) =>
        db.MissedBusReports.Where(report => report.UserId == userId)
                           .OrderByDescending(report => report.Id)
                           .ToListAsync();

    // Contributor: one of their own reports, or null. Someone else's report also gives null, so the
    // page cannot even tell whether that report exists.
    public Task<MissedBusReport?> FindMineAsync(int reportId, string userId) =>
        db.MissedBusReports.FirstOrDefaultAsync(report => report.Id == reportId && report.UserId == userId);

    // Contributor: change one of their reports. It goes back to Pending, because the admin approved
    // the old version, not this one.
    public async Task<List<string>> UpdateAsync(int reportId, string userId, ReportInput input)
    {
        MissedBusReport? report = await FindMineAsync(reportId, userId);
        if (report is null)
        {
            return ["This report does not exist."];
        }

        List<string> errors = Validate(input);
        if (errors.Count > 0)
        {
            return errors;
        }

        CopyInput(input, report);
        report.Status = ReportStatus.Pending;
        report.ReviewedAt = null;
        report.ReviewNote = null;   // the note was about the old version
        report.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync();
        return errors;
    }

    // Contributor: delete one of their reports. Returns false if it is not theirs (or does not exist).
    public async Task<bool> DeleteAsync(int reportId, string userId)
    {
        MissedBusReport? report = await FindMineAsync(reportId, userId);
        if (report is null)
        {
            return false;
        }
        db.MissedBusReports.Remove(report);
        await db.SaveChangesAsync();
        return true;
    }

    // Admin: all reports with a given status (or all when null), with the reporter's account loaded.
    public Task<List<MissedBusReport>> ListForReviewAsync(ReportStatus? status)
    {
        IQueryable<MissedBusReport> query = db.MissedBusReports.Include(report => report.User);
        if (status is ReportStatus wanted)
        {
            query = query.Where(report => report.Status == wanted);
        }
        return query.OrderByDescending(report => report.Id).ToListAsync();
    }

    public Task<int> CountPendingAsync() =>
        db.MissedBusReports.CountAsync(report => report.Status == ReportStatus.Pending);

    public Task<MissedBusReport?> FindAnyAsync(int reportId) =>
        db.MissedBusReports.Include(report => report.User).FirstOrDefaultAsync(report => report.Id == reportId);

    // The longest review note, the same as the column size in ApplicationDbContext.
    public const int MaxReviewNoteLength = 500;

    // Admin: approve or reject, with an optional note for the contributor. Returns the problems found;
    // an empty list means it was saved. A new decision replaces the old note (or removes it if empty).
    public async Task<List<string>> ReviewAsync(int reportId, ReportStatus decision, string? note = null)
    {
        List<string> errors = new List<string>();
        if (decision == ReportStatus.Pending)
        {
            errors.Add("A review must approve or reject the report.");
        }
        string? tidiedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (tidiedNote is not null && tidiedNote.Length > MaxReviewNoteLength)
        {
            errors.Add($"The note can be at most {MaxReviewNoteLength} characters.");
        }

        MissedBusReport? report = await db.MissedBusReports.FindAsync(reportId);
        if (report is null)
        {
            errors.Add("This report does not exist.");
        }
        if (errors.Count > 0)
        {
            return errors;
        }

        report!.Status = decision;
        report.ReviewNote = tidiedNote;
        report.ReviewedAt = clock.GetUtcNow();
        await db.SaveChangesAsync();
        return errors;
    }

    // Copies the form into the report, tidied: route in capitals, no stray spaces, empty notes as none.
    private static void CopyInput(ReportInput input, MissedBusReport report)
    {
        report.RouteShortName = input.RouteShortName.Trim().ToUpperInvariant();
        report.StopCode = input.StopCode.Trim();
        report.ServiceDate = input.ServiceDate!.Value;
        report.DueTime = input.DueTime!.Value;
        report.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
    }

    // The other way round, to fill the edit form.
    public static ReportInput ToInput(MissedBusReport report) => new ReportInput
    {
        RouteShortName = report.RouteShortName,
        StopCode = report.StopCode,
        ServiceDate = report.ServiceDate,
        DueTime = report.DueTime,
        Notes = report.Notes,
    };
}
