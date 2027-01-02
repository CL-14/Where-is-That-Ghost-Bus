namespace TfiBus.Web.Data;

// Where a report is in the admin's review. Stored as text ("Pending", ...) so the database is readable.
public enum ReportStatus
{
    Pending,
    Approved,
    Rejected
}

// One contributor's report of a bus that was due at a stop and never came (GitHub issue #31).
// EF Core turns this class into the MissedBusReports table: each property becomes a column.
public class MissedBusReport
{
    // The primary key. EF Core numbers new reports automatically (1, 2, 3, ...).
    public int Id { get; set; }

    // Who made the report: the Id of their account in AspNetUsers. Only they (and the admin) see it.
    public string UserId { get; set; } = "";

    // A "navigation property": lets EF Core load the account together with the report (for the email).
    public ApplicationUser? User { get; set; }

    // What the contributor saw, in the terms of the published timetable:
    public string RouteShortName { get; set; } = "";   // e.g. "27B", as on the bus and the timetable
    public string StopCode { get; set; } = "";         // the number on the stop's pole, e.g. "317"
    public DateOnly ServiceDate { get; set; }          // the day, in Irish time
    public TimeOnly DueTime { get; set; }              // when the bus was due, in Irish time
    public string? Notes { get; set; }                 // optional, e.g. "waited 40 minutes, the next one came"

    public ReportStatus Status { get; set; } = ReportStatus.Pending;

    // The admin's optional note on their decision, shown to the contributor on My reports
    // (for example "The 27B was cancelled that morning, see the alerts"). Cleared when the report is edited.
    public string? ReviewNote { get; set; }

    // When the report was created, last edited, and last reviewed by the admin (all UTC).
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}
