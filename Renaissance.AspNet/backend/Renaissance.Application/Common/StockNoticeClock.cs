namespace Renaissance.Application.Common;

/// <summary>
/// When the low-stock message is open: a few minutes, then folded into an icon, then open again after an hour.
/// Shared by the web app and the tablet.
/// </summary>
public static class StockNoticeClock
{
    public static readonly TimeSpan Open = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan Folded = TimeSpan.FromHours(1);

    /// <summary>Whether the message is open now, when this round began, and how long until that changes.</summary>
    /// <param name="since">When the last round began, or null when nothing was shown yet.</param>
    public static (bool IsOpen, DateTime Since, TimeSpan Next) At(DateTime? since, DateTime now)
    {
        // A time ahead of the clock means the clock was changed, so start again.
        if (since is not { } began || began > now || now - began >= Open + Folded)
        {
            return (true, now, Open);
        }

        var passed = now - began;
        return passed < Open ? (true, began, Open - passed) : (false, began, Open + Folded - passed);
    }

    /// <summary>The start of a round whose message was closed just now: folded for the full hour.</summary>
    public static DateTime Closed(DateTime now) => now - Open;

    /// <summary>What is kept in the browser. It names the person, so the next one to sign in sees the message too.</summary>
    public static string Save(Guid? userId, DateTime since) => $"{userId}|{since.Ticks}";

    public static DateTime? Read(string? saved, Guid? userId)
        => saved?.Split('|') is [var who, var ticks] && who == userId.ToString()
            && long.TryParse(ticks, out var value) && value >= 0 && value <= DateTime.MaxValue.Ticks
            ? new DateTime(value, DateTimeKind.Utc)
            : null;
}
