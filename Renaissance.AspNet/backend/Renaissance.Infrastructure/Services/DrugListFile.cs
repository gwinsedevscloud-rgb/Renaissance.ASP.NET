using System.Globalization;
using System.IO.Compression;
using ClosedXML.Excel;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;

namespace Renaissance.Infrastructure.Services;

public sealed class DrugListFile : IDrugListFile
{
    private const int MaxRows = 2000;
    private const long MaxUnpackedBytes = 60 * 1024 * 1024;

    // The first heading found wins, so the plainest name comes first.
    private static readonly string[] NameHeadings =
        ["medicine", "medicines", "medicinename", "nameofmedicine", "drug", "drugs", "drugname", "nameofdrug", "genericname", "product", "item", "itemname", "name", "description"];
    private static readonly string[] CategoryHeadings =
        ["group", "medicinegroup", "druggroup", "category", "drugcategory", "medicinecategory", "drugclass", "class", "therapeuticclass", "type"];
    private static readonly string[] DosageHeadings = ["dose", "dosage", "strength", "dosestrength"];
    private static readonly string[] FrequencyHeadings = ["howoften", "frequency", "freq", "timesaday", "timesperday"];
    private static readonly string[] QuantityHeadings = ["quantity", "qty", "totalquantity", "totalqty", "quantityavailable", "qtyavailable", "available", "stock", "total"];
    private static readonly string[] UnitHeadings = ["unit", "units", "unitofmeasure", "uom"];

    public List<DrugFileRow> Read(Stream file)
    {
        using var workbook = Open(file);
        foreach (var sheet in workbook.Worksheets.Where(s => s.Visibility == XLWorksheetVisibility.Visible))
        {
            var used = sheet.RangeUsed();
            if (used is null)
            {
                continue;
            }

            // A title or logo often sits above the headings.
            foreach (var row in used.Rows().Take(20))
            {
                var headings = new Dictionary<string, int>();
                foreach (var cell in row.CellsUsed())
                {
                    headings.TryAdd(Plain(Text(cell)), cell.Address.ColumnNumber);
                }

                int? Column(string[] names) => names.Where(headings.ContainsKey).Select(n => (int?)headings[n]).FirstOrDefault();
                if (Column(NameHeadings) is not { } name)
                {
                    continue;
                }

                var category = Column(CategoryHeadings);
                var dosage = Column(DosageHeadings);
                var frequency = Column(FrequencyHeadings);
                if (category is null && dosage is null && frequency is null && headings.Count > 1)
                {
                    continue;
                }

                return ReadRows(sheet, row.WorksheetRow().RowNumber() + 1, used.LastRow().WorksheetRow().RowNumber(), name, category, dosage, frequency,
                    Column(QuantityHeadings), Column(UnitHeadings));
            }
        }

        throw new InvalidOperationException("No heading called Medicine was found. The headings should be Group, Medicine, Dose and How often. Download the example to see how.");
    }

    public byte[] Example(bool withQuantities = false)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Drug list");
        string[][] rows =
        [
            ["Group", "Medicine", "Dose", "How often", "Quantity", "Unit"],
            ["Antibiotic", "Amoxicillin 500 mg", "1 capsule", "Three times daily", "500", "capsules"],
            ["Analgesic", "Paracetamol 500 mg", "2 tablets", "Three times daily", "1000", "tablets"],
            ["Eye care", "Chloramphenicol eye drops", "1 drop", "Four times daily", "50", "bottles"],
            ["Other item", "Soap", "", "", "200", "pieces"]
        ];
        if (!withQuantities)
        {
            // The programme's drug list has medicines only, without numbers.
            rows = rows.SkipLast(1).Select(row => row[..4]).ToArray();
        }

        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 1, c + 1).Value = r > 0 && c == 4 ? int.Parse(rows[r][c], CultureInfo.InvariantCulture) : rows[r][c];
            }
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Column(1).Width = 20;
        sheet.Column(2).Width = 36;
        sheet.Column(3).Width = 18;
        sheet.Column(4).Width = 22;
        sheet.Column(5).Width = 12;
        sheet.Column(6).Width = 14;

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static List<DrugFileRow> ReadRows(IXLWorksheet sheet, int first, int last, int name, int? category, int? dosage, int? frequency,
        int? quantity, int? unit)
    {
        var rows = new List<DrugFileRow>();
        for (var number = first; number <= last; number++)
        {
            string Value(int? column) => column is null ? string.Empty : Text(sheet.Cell(number, column.Value));
            var row = new DrugFileRow(number, Value(category), Value(name), Value(dosage), Value(frequency)) { Unit = Value(unit) };
            if (quantity is { } column && Text(sheet.Cell(number, column)) is { Length: > 0 } typed)
            {
                row = Count(sheet.Cell(number, column), typed) is { } count ? row with { Quantity = count } : row with { QuantityProblem = typed };
            }

            if ((row.Category + row.Name + row.Dosage + row.Frequency).Length == 0)
            {
                continue;
            }

            if (rows.Count == MaxRows)
            {
                throw new InvalidOperationException($"The file has more than {MaxRows:N0} medicines. Split it into smaller files.");
            }

            rows.Add(row);
        }

        return rows.Count > 0 ? rows : throw new InvalidOperationException("The file has headings but no medicines under them.");
    }

    private static XLWorkbook Open(Stream file)
    {
        var tooLarge = false;
        try
        {
            // A small file can unpack into something far larger than the server should load.
            using (var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true))
            {
                tooLarge = archive.Entries.Sum(e => e.Length) > MaxUnpackedBytes;
            }

            if (!tooLarge)
            {
                file.Position = 0;
                return new XLWorkbook(file);
            }
        }
        catch (Exception)
        {
            // Damaged, protected or not Excel at all: ClosedXML throws many kinds, and the user can do the same about each.
        }

        throw new InvalidOperationException(tooLarge
            ? "The file is too large. Keep only the drug list in it."
            : "The file could not be read. Open it in Excel, choose Save As, and save it as an Excel Workbook (.xlsx) without a password.");
    }

    /// <summary>What Excel shows in the cell. A merged cell counts for every row it covers.</summary>
    private static string Text(IXLCell cell)
    {
        if (cell.IsMerged())
        {
            cell = cell.MergedRange().FirstCell();
        }

        // Saved results are used, so formulas from the file are never worked out here.
        var text = cell.HasFormula ? cell.CachedValue.ToString() : cell.GetFormattedString();
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The number in a cell, whether Excel holds it as a number or as text such as "1,000".</summary>
    private static int? Count(IXLCell cell, string text)
    {
        var value = cell.HasFormula ? cell.CachedValue : cell.Value;
        var number = value.IsNumber ? value.GetNumber()
            : double.TryParse(text, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) ? parsed
            : 0;
        return number is >= 1 and <= 1_000_000 && number == Math.Floor(number) ? (int)number : null;
    }

    private static string Plain(string heading) => new([.. heading.ToLowerInvariant().Where(char.IsLetter)]);
}
