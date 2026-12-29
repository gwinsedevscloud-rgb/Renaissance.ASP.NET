namespace Renaissance.Application.Common;

/// <summary>
/// The usual results of each kind of lab test, so staff choose instead of typing. Tests that give a number,
/// and tests we do not know, have no choices and are typed.
/// </summary>
public static class LabResults
{
    private static readonly string[] Reactivity = ["Reactive", "Non-reactive"];
    private static readonly string[] Presence = ["Positive", "Negative"];
    private static readonly string[] Genotypes = ["AA", "AS", "AC", "SS", "SC"];
    private static readonly string[] BloodGroups = ["O+", "O-", "A+", "A-", "B+", "B-", "AB+", "AB-"];

    // These measure an amount even when the name also mentions an infection, for example "HIV viral load".
    private static readonly string[] Measured = ["load", "cd4", "count", "titre", "titer", "level", "quantitative"];

    private static readonly string[] ReactivityTests = ["hiv", "syphilis", "vdrl", "rpr"];

    private static readonly string[] PresenceTests =
    [
        "malaria", "hepatitis", "hbsag", "hcv", "hbv", "psa", "prostate", "typhoid", "widal", "tuberculosis", "genexpert", "afb",
        "pregnancy", "pylori", "gonorrh", "chlamydia", "covid", "occult blood"
    ];

    public static IReadOnlyList<string> Choices(string? testName)
    {
        var name = testName?.Trim().ToLowerInvariant() ?? string.Empty;
        bool Has(string[] terms) => terms.Any(t => name.Contains(t, StringComparison.Ordinal));

        if (name.Length == 0 || Has(Measured))
        {
            return [];
        }

        return Has(ReactivityTests) ? Reactivity
            : Has(PresenceTests) ? Presence
            : name.Contains("genotype") ? Genotypes
            : name.Contains("blood group") ? BloodGroups
            : [];
    }

    /// <summary>The choice that says the same as an earlier typed result, for example "non reactive" is Non-reactive.</summary>
    public static string? Match(string? testName, string? result)
        => string.IsNullOrWhiteSpace(result) ? null : Choices(testName).FirstOrDefault(c => Plain(c) == Plain(result));

    private static string Plain(string text)
    {
        var value = text.Trim().ToLowerInvariant();
        return value.StartsWith("non") ? value.Replace("-", "").Replace(" ", "") : value;
    }
}
