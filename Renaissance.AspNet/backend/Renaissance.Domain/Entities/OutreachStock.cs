namespace Renaissance.Domain.Entities;

public enum StockCategory
{
    Medicine = 1,
    Net = 2,
    LabItem = 3,
    Other = 4
}

/// <summary>A drug, net, test kit or other item an outreach carries, with how many are left.</summary>
public class OutreachStockItem : AuditEntity
{
    public Guid Id { get; set; }
    public Guid CareProgramId { get; set; }
    public CareProgram? CareProgram { get; set; }
    public StockCategory Category { get; set; } = StockCategory.Medicine;
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    /// <summary>The kit or reagent a lab test uses.</summary>
    public string? KitName { get; set; }
    public int QuantityReceived { get; set; }
    public int QuantityOnHand { get; set; }
    /// <summary>At or below this the item is flagged as almost out of stock.</summary>
    public int LowStockLevel { get; set; } = 5;
    /// <summary>One is given out for every registration on this outreach (e.g. a net or a deworming tablet).</summary>
    public bool GivePerRegistration { get; set; }
    public ICollection<OutreachStockDay> Days { get; set; } = [];
}

/// <summary>How many of an item are meant for one day of the outreach. No more than this, plus what earlier days left over, is given that day.</summary>
public class OutreachStockDay
{
    public Guid StockItemId { get; set; }
    public OutreachStockItem? StockItem { get; set; }
    public DateTime Date { get; set; }
    public int Quantity { get; set; }
}

/// <summary>Every change to an item's quantity, so any figure can be explained.</summary>
public class OutreachStockMovement
{
    public Guid Id { get; set; }
    public Guid StockItemId { get; set; }
    public OutreachStockItem? StockItem { get; set; }
    /// <summary>Change to the quantity on hand. Negative when given out.</summary>
    public int Change { get; set; }
    /// <summary>Given out but not available in stock (captured offline after the item ran out).</summary>
    public int Shortfall { get; set; }
    public string Reason { get; set; } = string.Empty;
    /// <summary>The prescription, lab test or registration that used the item.</summary>
    public Guid? SourceRecordId { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
