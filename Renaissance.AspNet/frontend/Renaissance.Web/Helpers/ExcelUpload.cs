using Microsoft.AspNetCore.Components.Forms;

namespace Renaissance.Web.Helpers;

/// <summary>Takes in an Excel list the user picked, or says in plain words why it cannot be used.</summary>
public static class ExcelUpload
{
    private const long MaxBytes = 5 * 1024 * 1024;

    public static async Task<byte[]> ReadAsync(IBrowserFile file)
    {
        if (!file.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Choose an Excel file that ends in .xlsx. For an older file, open it in Excel, choose Save As, and pick Excel Workbook (.xlsx).");
        }

        if (file.Size > MaxBytes)
        {
            throw new InvalidOperationException("The file is larger than 5 MB. Keep only the drug list in it.");
        }

        using var buffer = new MemoryStream();
        await using var stream = file.OpenReadStream(MaxBytes);
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }
}
