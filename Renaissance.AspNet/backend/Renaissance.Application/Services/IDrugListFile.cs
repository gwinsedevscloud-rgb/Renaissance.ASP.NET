using Renaissance.Application.DTOs;

namespace Renaissance.Application.Services;

/// <summary>Drug lists kept in Excel.</summary>
public interface IDrugListFile
{
    /// <summary>Reads the lines under the headings. Throws with a message for the user when the file cannot be used.</summary>
    List<DrugFileRow> Read(Stream file);

    /// <summary>An example to fill in, with the headings the import looks for.</summary>
    byte[] Example(bool withQuantities = false);
}
