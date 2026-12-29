using Renaissance.Domain.Entities;

namespace Renaissance.Application.Common;

/// <summary>Writes an item's plan for each day of its outreach.</summary>
public static class StockPlan
{
    public static void Set(OutreachStockItem item, List<DateTime> dates, List<int> plan)
    {
        foreach (var gone in item.Days.Where(d => !dates.Contains(d.Date.Date)).ToList())
        {
            item.Days.Remove(gone);
        }

        for (var n = 0; n < dates.Count; n++)
        {
            var day = item.Days.FirstOrDefault(d => d.Date.Date == dates[n]);
            if (day is null)
            {
                item.Days.Add(new OutreachStockDay { StockItemId = item.Id, Date = dates[n], Quantity = plan[n] });
            }
            else
            {
                day.Quantity = plan[n];
            }
        }
    }

    public static List<StockDay> Of(OutreachStockItem item) => item.Days.Select(d => new StockDay(d.Date.Date, d.Quantity)).ToList();

    /// <summary>Plans what is on hand over the open days. Days that are over stay as they are, or take what was really given.</summary>
    public static void Share(OutreachStockItem item, List<DateTime> dates, DateTime today, List<int> shares, Func<DateTime, int>? given = null)
    {
        var past = dates.Where(d => d < today.Date).ToList();
        var plan = past.Select(d => given?.Invoke(d) ?? item.Days.FirstOrDefault(x => x.Date.Date == d)?.Quantity ?? 0).ToList();

        // What was given today already, less what earlier days left over, so that the plan adds up to what was received.
        plan.Add(Math.Max(0, item.QuantityReceived - plan.Sum() - shares.Skip(1).Sum()));
        plan.AddRange(shares.Skip(1));
        Set(item, dates, plan);
    }
}
