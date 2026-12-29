namespace Renaissance.Application.Common;

/// <summary>A medicine on a programme's drug list. Shared by the server, the web app and the tablet.</summary>
public class ListedDrug
{
    public string Category { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Dosage { get; set; } = string.Empty;
    public string Frequency { get; set; } = string.Empty;
    public string Duration { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public string Instructions => Medicines.Instructions(Dosage, Frequency, Duration);
}

/// <summary>A medicine a clinician prescribed in a consultation. The id follows it to the pharmacy.</summary>
public class PrescribedDrug
{
    public Guid Id { get; set; }
    public string? DrugCategory { get; set; }
    public string DrugName { get; set; } = string.Empty;
    public string? Dosage { get; set; }
    public string? Frequency { get; set; }
    public string? Duration { get; set; }
    public int Quantity { get; set; } = 1;

    /// <summary>Already given or declined at the pharmacy, so it can no longer be taken off the consultation.</summary>
    public bool Handled { get; set; }
}

public static class Medicines
{
    /// <summary>Medicines the eye clinic hands out itself are listed under this category.</summary>
    public const string EyeCare = "Eye care";
    public const string Net = "ITN";
    public const string NetName = "Insecticide-Treated Net (ITN)";

    public const string Condoms = "Condoms";

    public const string GivenAtAncillary = "Given at Ancillary";

    /// <summary>
    /// The group of a net or of condoms, or null for a real medicine. In Health-in-Motion these are prescribed
    /// in Consultation only and given at the Pharmacy only.
    /// </summary>
    public static string? SupplyGroup(string? category, string? name = null)
        => Same(category, Net) || Same(name, NetName) ? Net
            : Same(category, Condoms) || ServiceForms.IsCondom(name) ? Condoms
            : null;

    public static bool IsSupply(string? category, string? name = null) => SupplyGroup(category, name) is not null;

    public static readonly string[] SubstituteReasons =
        ["Out of stock", "Expired", "Not supplied to this programme", "Patient reacts to it", "Patient already takes it"];

    /// <summary>How many days a quantity lasts at one unit a dose, or null when the frequency does not say.</summary>
    public static int? DaysFor(int quantity, string? frequency)
    {
        var text = frequency?.ToLowerInvariant() ?? string.Empty;
        var timesADay = text.Contains("every 6") || text.Contains("four times") ? 4
            : text.Contains("every 8") || text.Contains("three times") ? 3
            : text.Contains("every 12") || text.Contains("twice") ? 2
            : text.Contains("once daily") || text.Contains("at night") || text.Contains("every morning") ? 1
            : 0;
        return timesADay == 0 || text.Contains("week") || quantity < timesADay ? null : Math.Min(365, quantity / timesADay);
    }

    public static string Instructions(params string?[] parts)
        => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    public static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
