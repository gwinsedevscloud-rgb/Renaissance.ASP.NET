namespace Renaissance.Application.DTOs;

/// <summary>One line of an Excel drug list, as typed.</summary>
public record DrugFileRow(int Row, string Category, string Name, string Dosage, string Frequency);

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
