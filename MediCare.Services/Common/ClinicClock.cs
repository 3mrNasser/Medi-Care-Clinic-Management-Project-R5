namespace MediCare.Services.Common;

/// <summary>
/// The clinic's "now", always in Egypt time — whatever time zone the hosting server runs in.
/// Use this instead of <see cref="DateTime.Now"/> for anything patients or doctors see (today, past times, reminders).
/// </summary>
public static class ClinicClock
{
    private static readonly TimeZoneInfo Zone = FindZone();

    /// <summary>Current date and time in Egypt.</summary>
    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);

    /// <summary>Today's date in Egypt.</summary>
    public static DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>A stored UTC time shown in Egypt time.</summary>
    public static DateTime ToClinicTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    /// <summary>An Egypt date and time converted to UTC (e.g. to filter UTC timestamps by an Egypt day).</summary>
    public static DateTime ToUtc(DateTime clinicTime) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(clinicTime, DateTimeKind.Unspecified), Zone);

    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Africa/Cairo", "Egypt Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("Egypt", TimeSpan.FromHours(2), "Egypt", "Egypt");
    }
}
