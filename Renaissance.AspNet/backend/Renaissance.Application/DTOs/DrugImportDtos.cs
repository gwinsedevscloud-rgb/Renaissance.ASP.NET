namespace Renaissance.Application.DTOs;

/// <summary>One line of an Excel drug list, as typed.</summary>
public record DrugFileRow(int Row, string Category, string Name, string Dosage, string Frequency)
{
    /// <summary>A whole number above zero, or null when the cell is empty or says something else.</summary>
    public int? Quantity { get; init; }

    /// <summary>What the quantity cell says when it is not a usable number.</summary>
    public string? QuantityProblem { get; init; }
    public string Unit { get; init; } = string.Empty;
}

public enum DrugImportAction
{
    Add,
    Change,
    Same,
    Skip
}

/// <summary>What the import does with one line of the file.</summary>
public class DrugImportLine
{
    public int Row { get; set; }
    public DrugImportAction Action { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Dosage { get; set; } = string.Empty;
    public string Frequency { get; set; } = string.Empty;

    /// <summary>Why a line is left out, or what changes.</summary>
    public string? Note { get; set; }
}
