namespace Renaissance.Application.Common;

/// <summary>How many of an item are meant for one day of an outreach.</summary>
public record StockDay(DateTime Date, int Quantity);

/// <summary>
/// Shares an outreach's quantities over its days. What is kept for later days cannot be given today;
/// what a day leaves over can be given on the next. Shared by the server, the web app and the tablet.
/// </summary>
public static class DaySplit
{
    public static List<DateTime> Dates(DateTime start, DateTime end)
        => Enumerable.Range(0, Math.Max(0, (end.Date - start.Date).Days) + 1).Select(n => start.Date.AddDays(n)).ToList();

    /// <summary>The days that can still be planned: today and later, or every day before the outreach starts.</summary>
    public static List<DateTime> OpenDates(DateTime start, DateTime end, DateTime today)
        => Dates(start, end).Where(d => d >= today.Date).ToList();

    /// <summary>What can be given today. An item without a plan has no daily limit.</summary>
    public static int LeftToday(int onHand, IReadOnlyCollection<StockDay> plan, DateTime today)
        => Math.Max(0, onHand - KeptForLater(plan, today));

    /// <summary>What must stay on the shelf today, for the days after it.</summary>
    public static int KeptForLater(IReadOnlyCollection<StockDay> plan, DateTime today)
    {
        if (plan.Count == 0)
        {
            return 0;
        }

        // An outreach that starts early uses its first day.
        var first = plan.Min(d => d.Date.Date);
        var day = today.Date < first ? first : today.Date;
        return plan.Where(d => d.Date.Date > day).Sum(d => d.Quantity);
    }

    /// <summary>What is on hand, over the open days. Leftovers of earlier days are in the first one.</summary>
    public static List<int> Shares(int onHand, IReadOnlyCollection<StockDay> plan, List<DateTime> open)
    {
        var shares = open.Select(d => plan.Where(p => p.Date.Date == d).Sum(p => p.Quantity)).ToList();
        if (shares.Count > 0)
        {
            shares[0] = Math.Max(0, onHand - shares.Skip(1).Sum());
        }

        return Fit(shares, onHand);
    }

    /// <summary>Makes the shares add up to a new total: more is spread evenly, less comes off the last days first.</summary>
    public static List<int> Fit(List<int> shares, int total)
    {
        var fitted = shares.ToList();
        var difference = total - fitted.Sum();
        if (difference > 0)
        {
            return fitted.Zip(Even(difference, fitted.Count), (a, b) => a + b).ToList();
        }

        for (var n = fitted.Count - 1; n >= 0 && difference < 0; n--)
        {
            var less = Math.Min(fitted[n], -difference);
            fitted[n] -= less;
            difference += less;
        }

        return fitted;
    }

    /// <summary>Even shares; what cannot be shared evenly goes to the first days.</summary>
    public static List<int> Even(int quantity, int days)
        => Enumerable.Range(0, Math.Max(1, days)).Select(n => quantity / Math.Max(1, days) + (n < quantity % Math.Max(1, days) ? 1 : 0)).ToList();
}
