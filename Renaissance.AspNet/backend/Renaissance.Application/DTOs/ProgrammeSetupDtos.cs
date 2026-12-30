using Renaissance.Application.Common;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.DTOs;

/// <summary>Everything entered for an outreach in the guided setup.</summary>
public class ProgrammeSetupDto
{
    public CareProgramDto Program { get; set; } = new();
    /// <summary>The service points that can be chosen, in patient order.</summary>
    public IReadOnlyList<AppModule> AvailablePoints { get; set; } = [];
    public IReadOnlyList<AppModule> UsualPoints { get; set; } = [];
    /// <summary>Medicines, nets and other items to give out.</summary>
    public List<SetupItemDto> Items { get; set; } = [];
    public List<SetupItemDto> LabTests { get; set; } = [];
    /// <summary>Medicines to pick from: the standard ones and those of earlier outreaches, with their prescriptions.</summary>
    public List<ListedDrug> DrugOptions { get; set; } = [];
    public List<string> LabOptions { get; set; } = [];
}

public class SetupItemDto
{
    public StockCategory Kind { get; set; } = StockCategory.Medicine;
    public string Name { get; set; } = string.Empty;
    /// <summary>The medicine's group, such as Antibiotic.</summary>
    public string Category { get; set; } = string.Empty;
    public string Dosage { get; set; } = string.Empty;
    public string Frequency { get; set; } = string.Empty;
    public string Duration { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public string? KitName { get; set; }
    public int Quantity { get; set; }
    public int LowStockLevel { get; set; } = 5;
    /// <summary>One number for each day of the outreach. Left empty, the quantity is shared evenly.</summary>
    public List<int> Days { get; set; } = [];
}

public class SaveServicePointsRequest
{
    public List<AppModule> ServicePoints { get; set; } = [];
}

/// <summary>A new outreach like an earlier one: its own details, and which parts to take over.</summary>
public class CopyProgrammeRequest
{
    public SaveCareProgramRequest Program { get; set; } = new();
    public bool ServicePoints { get; set; } = true;
    public bool Staff { get; set; } = true;
    public bool Items { get; set; } = true;
    public bool LabTests { get; set; } = true;
    /// <summary>Off, the medicines and tests are taken over and their quantities are entered again.</summary>
    public bool Quantities { get; set; } = true;
}

public class SetConnectionRequest
{
    public bool WorksOffline { get; set; }
}

public class FinishSetupRequest
{
    /// <summary>Start the outreach straight away, so its staff can sign in.</summary>
    public bool Start { get; set; }
}
