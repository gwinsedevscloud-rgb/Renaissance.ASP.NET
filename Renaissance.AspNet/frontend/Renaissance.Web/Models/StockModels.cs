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
}

public class SaveStockItemRequest
{
    public StockCategory Category { get; set; } = StockCategory.Medicine;
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public int? Quantity { get; set; }
    public int LowStockLevel { get; set; } = 5;
    public bool GivePerRegistration { get; set; }
}
