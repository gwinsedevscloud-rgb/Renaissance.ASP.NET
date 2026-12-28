namespace Renaissance.Application.Common;

/// <summary>
/// Nigerian clock time (UTC+1, no daylight saving), whatever time zone the server runs in. Records are stored in UTC.
/// Shared by the server and the web app.
/// </summary>
public static class NigeriaTime
{
    private static readonly TimeSpan Ahead = TimeSpan.FromHours(1);

    public static DateTime From(DateTime utc)
        => DateTime.SpecifyKind((utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : utc) + Ahead, DateTimeKind.Unspecified);

    public static DateTime Today => From(DateTime.UtcNow).Date;

    /// <summary>The moment, in UTC, at which that day starts in Nigeria.</summary>
    public static DateTime StartOfDayUtc(DateTime day) => DateTime.SpecifyKind(day.Date - Ahead, DateTimeKind.Utc);
}
