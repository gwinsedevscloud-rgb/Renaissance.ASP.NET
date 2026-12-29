namespace Renaissance.Application.Common;

/// <summary>Shares an outreach's quantities over its days. Shared by the server and the web app.</summary>
public static class DaySplit
{
    public static List<DateTime> Dates(DateTime start, DateTime end)
        => Enumerable.Range(0, Math.Max(0, (end.Date - start.Date).Days) + 1).Select(n => start.Date.AddDays(n)).ToList();

    /// <summary>Even shares; what cannot be shared evenly goes to the first days.</summary>
    public static List<int> Even(int quantity, int days)
        => Enumerable.Range(0, Math.Max(1, days)).Select(n => quantity / Math.Max(1, days) + (n < quantity % Math.Max(1, days) ? 1 : 0)).ToList();
}
