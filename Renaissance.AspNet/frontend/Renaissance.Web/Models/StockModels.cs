using Renaissance.Application.Common;

namespace Renaissance.Web.Models;

public enum StockCategory
{
    Medicine = 1,
    Net = 2,
    LabItem = 3,
    Other = 4
}

public class StockItem
{
    public Guid Id { get; set; }
    public Guid CareProgramId { get; set; }
    public string ProgramName { get; set; } = string.Empty;
    public StockCategory Category { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public int QuantityReceived { get; set; }
    public int QuantityOnHand { get; set; }
    public int LowStockLevel { get; set; }
    public bool GivePerRegistration { get; set; }
    public int Shortfall { get; set; }
    public int QuantityGiven { get; set; }
    public bool IsOut { get; set; }
    public bool IsLow { get; set; }
    public List<StockDay> Days { get; set; } = [];

    /// <summary>What can be given now. Less than what is on hand while some is kept for later days.</summary>
    public int Left => DaySplit.LeftToday(QuantityOnHand, Days, NigeriaTime.Today);
    public bool CannotGive => Left <= 0;
    public string LeftText => IsOut ? "Out of stock"
        : CannotGive ? "Finished for today"
        : Left < QuantityOnHand ? $"{Left} left today"
        : $"{Left} left";
}

public class SaveStockItemRequest
{
    public StockCategory Category { get; set; } = StockCategory.Medicine;
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public int? Quantity { get; set; }
    public int LowStockLevel { get; set; } = 5;
    public bool GivePerRegistration { get; set; }
    /// <summary>Shares for today and the days after it.</summary>
    public List<int>? Days { get; set; }
}
