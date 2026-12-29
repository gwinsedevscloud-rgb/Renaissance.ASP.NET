using Renaissance.Domain.Entities;

namespace Renaissance.Application.DTOs;

public class StockItemDto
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
    /// <summary>Recorded offline after stock ran out, so not available to deduct.</summary>
    public int Shortfall { get; set; }
    public int QuantityGiven { get; set; }
    public bool IsOut => QuantityOnHand <= 0;
    public bool IsLow => !IsOut && QuantityOnHand <= LowStockLevel;
}

public class SaveStockItemRequest
{
    public StockCategory Category { get; set; } = StockCategory.Medicine;
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    /// <summary>Opening quantity when adding. When editing, the counted quantity now; null leaves it as it is.</summary>
    public int? Quantity { get; set; }
    public int LowStockLevel { get; set; } = 5;
    public bool GivePerRegistration { get; set; }
}

public class ReceiveStockRequest
{
    public int Quantity { get; set; }
}

/// <summary>Planned and given-out numbers for each day of an outreach. The lists line up with <see cref="Dates"/>.</summary>
public class DailyStockDto
{
    public List<DateTime> Dates { get; set; } = [];
    public List<DailyStockItemDto> Items { get; set; } = [];
}

public class DailyStockItemDto
{
    public string Name { get; set; } = string.Empty;
    public StockCategory Category { get; set; }
    public string? Unit { get; set; }
    public int QuantityOnHand { get; set; }
    public List<int> Planned { get; set; } = [];
    public List<int> Given { get; set; } = [];
}
