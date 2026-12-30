using Renaissance.Application.Common;

namespace Renaissance.Web.Models;

public class ProgrammeSetup
{
    public CareProgramDto Program { get; set; } = new();
    public List<AppModule> AvailablePoints { get; set; } = [];
    public List<AppModule> UsualPoints { get; set; } = [];
    public List<SetupItem> Items { get; set; } = [];
    public List<SetupItem> LabTests { get; set; } = [];
    public List<ListedDrug> DrugOptions { get; set; } = [];
    public List<string> LabOptions { get; set; } = [];
}

public class SetupItem
{
    public StockCategory Kind { get; set; } = StockCategory.Medicine;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Dosage { get; set; } = string.Empty;
    public string Frequency { get; set; } = string.Empty;
    public string Duration { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public string? KitName { get; set; }
    public int Quantity { get; set; }
    public int LowStockLevel { get; set; } = 5;
    public List<int> Days { get; set; } = [];
}

/// <summary>A new outreach like an earlier one: its own details, and which parts to take over.</summary>
public class CopyProgrammeRequest
{
    public SaveCareProgramRequest Program { get; set; } = new();
    public bool ServicePoints { get; set; } = true;
    public bool Staff { get; set; } = true;
    public bool Items { get; set; } = true;
    public bool LabTests { get; set; } = true;
    public bool Quantities { get; set; } = true;
}

public class DailyStock
{
    public List<DateTime> Dates { get; set; } = [];
    public List<DailyStockItem> Items { get; set; } = [];
}

public class DailyStockItem
{
    public string Name { get; set; } = string.Empty;
    public StockCategory Category { get; set; }
    public string? Unit { get; set; }
    public int QuantityOnHand { get; set; }
    public List<int> Planned { get; set; } = [];
    public List<int> Given { get; set; } = [];
    public List<int> CarriedOver { get; set; } = [];
    public int? LeftToday { get; set; }
}
