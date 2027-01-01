using System.Globalization;
using System.Text.RegularExpressions;

namespace Renaissance.Application.Common;

/// <summary>How serious a reading is, which decides its colour on screen.</summary>
public enum ClinicalLevel
{
    Unknown,
    /// <summary>Inside the normal range.</summary>
    Normal,
    /// <summary>Below the normal range.</summary>
    Low,
    /// <summary>Worth watching: overweight or borderline.</summary>
    Watch,
    /// <summary>Outside the normal range: high, obese or diabetic.</summary>
    High,
    /// <summary>Well outside the normal range: morbidly obese.</summary>
    Critical
}

/// <param name="Label">The category shown to the user, for example "High" or "Obese". Empty when the value falls in a gap in the given ranges.</param>
/// <param name="OutOfRange">True when the reading is flagged for triage or referral.</param>
/// <param name="Note">Shown instead of a range when the value falls in a gap, so the user checks it by hand.</param>
public sealed record ClinicalCategory(string Label, ClinicalLevel Level, bool OutOfRange, string RangeText, string? Note = null)
{
    public bool HasLabel => Label.Length > 0;

    /// <summary>CSS suffix: is-normal, is-low, is-watch, is-high or is-critical.</summary>
    public string CssSuffix => Level switch
    {
        ClinicalLevel.Normal => "is-normal",
        ClinicalLevel.Low => "is-low",
        ClinicalLevel.Watch => "is-watch",
        ClinicalLevel.High => "is-high",
        ClinicalLevel.Critical => "is-critical",
        _ => "is-empty"
    };
}

/// <summary>A lab value with the unit it was read in, for example 7.2 mmol/L.</summary>
public sealed record LabReading(double Value, string Unit, ClinicalCategory? Category);

/// <summary>
/// Automatic classification of triage and laboratory values, using the ranges in the MedReach requirements.
/// BMI is calculated from weight and height; the adult categories apply from 18 years.
/// </summary>
public static partial class ClinicalRanges
{
    public const int AdultAgeYears = 18;
    public const double GlucoseMmolFactor = 18.0182;
    public const double CholesterolMmolFactor = 38.67;

    // ---------- Body mass index ----------

    public static double? Bmi(double? weightKg, double? heightCm)
    {
        if (weightKg is null or <= 0 || heightCm is null or <= 0)
        {
            return null;
        }

        var metres = heightCm.Value / 100d;
        return Math.Round(weightKg.Value / (metres * metres), 1);
    }

    /// <summary>Null when the BMI is missing or the patient is under 18, where adult categories do not apply.</summary>
    public static ClinicalCategory? ClassifyBmi(double? bmi, int? ageYears)
    {
        if (bmi is null || ageYears is < AdultAgeYears)
        {
            return null;
        }

        return bmi switch
        {
            < 18.5 => new("Underweight", ClinicalLevel.Low, true, "Less than 18.5"),
            < 25 => new("Normal", ClinicalLevel.Normal, false, "18.5 – 24.9"),
            < 30 => new("Overweight", ClinicalLevel.Watch, true, "25 – 29.9"),
            < 40 => new("Obese", ClinicalLevel.High, true, "30 – 39.9"),
            _ => new("Morbidly obese", ClinicalLevel.Critical, true, "40 or more")
        };
    }

    /// <summary>Age in whole years, or null when it was not recorded. Months, weeks and days count as under one year.</summary>
    public static int? AgeInYears(int? age, string? ageUnit)
    {
        if (age is null or < 0)
        {
            return null;
        }

        var unit = ageUnit?.Trim().ToLowerInvariant() ?? "years";
        return unit.StartsWith("year") || unit.Length == 0 ? age : 0;
    }

    // ---------- Blood pressure ----------

    public const int BloodPressureFromYears = 5;

    /// <summary>MedReach does not take blood pressure of children under 5. An age that was not recorded does not stop it.</summary>
    public static bool TakesBloodPressure(int? ageYears) => ageYears is not < BloodPressureFromYears;

    /// <summary>
    /// High when the systolic is above 140 or the diastolic above 90. Low when the systolic is below 90 or the
    /// diastolic below 50. Otherwise normal: 90–140 / 50–90. Colours: green normal, red high, blue low.
    /// </summary>
    public static ClinicalCategory? ClassifyBloodPressure(int? systolic, int? diastolic)
    {
        if (systolic is null or <= 0 || diastolic is null or <= 0)
        {
            return null;
        }

        var high = systolic > 140 || diastolic > 90;
        var low = systolic < 90 || diastolic < 50;
        if (high && low)
        {
            return new("High and low", ClinicalLevel.High, true, "One reading is high and the other is low");
        }

        if (high)
        {
            return new("High", ClinicalLevel.High, true, "Greater than 140/90");
        }

        if (low)
        {
            return new("Low", ClinicalLevel.Low, true, "Less than 90/50");
        }

        return new("Normal", ClinicalLevel.Normal, false, "90–140 / 50–90");
    }

    /// <summary>Which number puts a reading outside the normal range, in plain words. Null when it is normal or incomplete.</summary>
    public static string? BloodPressureReason(int? systolic, int? diastolic)
    {
        if (ClassifyBloodPressure(systolic, diastolic) is not { OutOfRange: true })
        {
            return null;
        }

        var upper = systolic > 140 ? "above 140" : systolic < 90 ? "below 90" : null;
        var lower = diastolic > 90 ? "above 90" : diastolic < 50 ? "below 50" : null;
        return (upper, lower) switch
        {
            (not null, null) => $"upper number {upper}",
            (null, not null) => $"lower number {lower}",
            _ => $"upper number {upper}, lower number {lower}"
        };
    }

    // ---------- Temperature and pulse ----------

    public static ClinicalCategory? ClassifyTemperature(double? celsius) => celsius switch
    {
        null => null,
        >= 38.0 => new("High", ClinicalLevel.High, true, "38.0 °C or more"),
        >= 37.3 => new("Raised", ClinicalLevel.Watch, true, "37.3 – 37.9 °C"),
        < 36.0 => new("Low", ClinicalLevel.Low, true, "Less than 36.0 °C"),
        _ => new("Normal", ClinicalLevel.Normal, false, "36.0 – 37.2 °C")
    };

    /// <summary>Null under 18, where a faster pulse is normal.</summary>
    public static ClinicalCategory? ClassifyPulse(int? perMinute, int? ageYears) => perMinute switch
    {
        null => null,
        _ when ageYears is < AdultAgeYears => null,
        > 100 => new("High", ClinicalLevel.High, true, "Above 100"),
        < 60 => new("Low", ClinicalLevel.Low, true, "Less than 60"),
        _ => new("Normal", ClinicalLevel.Normal, false, "60 – 100")
    };

    // ---------- Laboratory ----------

    public static bool IsRandomBloodSugar(string? testName)
    {
        var name = Normalize(testName);
        return name is "random blood sugar" or "random blood glucose" or "rbs" or "rbg";
    }

    public static bool IsCholesterol(string? testName) => Normalize(testName) is "cholesterol" or "total cholesterol";

    public static bool IsClassifiedLabTest(string? testName) => IsRandomBloodSugar(testName) || IsCholesterol(testName);

    /// <summary>
    /// Reads a result such as "150", "150 mg/dL" or "8.3 mmol/L". A bare number is mg/dL; for blood sugar a bare
    /// number below 35 is read as mmol/L, and for cholesterol below 25, since mg/dL values are never that low.
    /// </summary>
    public static LabReading? ReadLabResult(string? testName, string? result)
    {
        if (!IsClassifiedLabTest(testName) || string.IsNullOrWhiteSpace(result))
        {
            return null;
        }

        var match = NumberPattern().Match(result);
        if (!match.Success || !double.TryParse(match.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0)
        {
            return null;
        }

        var text = result.ToLowerInvariant();
        var sugar = IsRandomBloodSugar(testName);
        bool mmol;
        if (text.Contains("mmol") || text.Contains("mm/l"))
        {
            mmol = true;
        }
        else if (text.Contains("mg"))
        {
            mmol = false;
        }
        else
        {
            mmol = value < (sugar ? 35 : 25);
        }

        var category = sugar ? ClassifyBloodSugar(value, mmol) : ClassifyCholesterol(value, mmol);
        return new LabReading(value, mmol ? "mmol/L" : "mg/dL", category);
    }

    /// <summary>
    /// Random blood sugar. mg/dL: low below 72, normal 72–139, pre-diabetic 140–199, diabetic above 200.
    /// mmol/L: low below 4.0, normal 4.0–7.8, pre-diabetic up to 11.0, diabetic above 11.1.
    /// The requirements leave 200 mg/dL and 11.1 mmol/L in no range, so those are flagged without a category.
    /// </summary>
    public static ClinicalCategory ClassifyBloodSugar(double value, bool mmol)
    {
        if (mmol)
        {
            value = Math.Round(value, 1);
            return value switch
            {
                < 4.0 => new("Low", ClinicalLevel.Low, true, "Less than 4.0 mmol/L"),
                <= 7.8 => new("Normal", ClinicalLevel.Normal, false, "4.0 – 7.8 mmol/L"),
                <= 11.0 => new("Pre-diabetic", ClinicalLevel.Watch, true, "7.9 – 11.0 mmol/L"),
                <= 11.1 => Gap("Above the pre-diabetic range (up to 11.0) and not above 11.1 mmol/L"),
                _ => new("Diabetic", ClinicalLevel.High, true, "Above 11.1 mmol/L")
            };
        }

        return value switch
        {
            < 72 => new("Low", ClinicalLevel.Low, true, "Less than 72 mg/dL"),
            < 140 => new("Normal", ClinicalLevel.Normal, false, "72 – 139 mg/dL"),
            < 200 => new("Pre-diabetic", ClinicalLevel.Watch, true, "140 – 199 mg/dL"),
            <= 200 => Gap("Above the pre-diabetic range (140–199) and not above 200 mg/dL"),
            _ => new("Diabetic", ClinicalLevel.High, true, "Above 200 mg/dL")
        };
    }

    /// <summary>
    /// Total cholesterol. mg/dL: low below 120, normal 121–199, borderline 200–239, high 240 or more.
    /// mmol/L: normal 3.1–5.1, borderline 5.2–6.2, high above 6.2. Below 3.1 mmol/L is low, matching below 120 mg/dL.
    /// The requirements leave 120 mg/dL in no range, so it is flagged without a category.
    /// </summary>
    public static ClinicalCategory ClassifyCholesterol(double value, bool mmol)
    {
        if (mmol)
        {
            value = Math.Round(value, 1);
            return value switch
            {
                < 3.1 => new("Low", ClinicalLevel.Low, true, "Less than 3.1 mmol/L"),
                <= 5.1 => new("Normal", ClinicalLevel.Normal, false, "3.1 – 5.1 mmol/L"),
                <= 6.2 => new("Borderline", ClinicalLevel.Watch, true, "5.2 – 6.2 mmol/L"),
                _ => new("High", ClinicalLevel.High, true, "Above 6.2 mmol/L")
            };
        }

        return value switch
        {
            < 120 => new("Low", ClinicalLevel.Low, true, "Less than 120 mg/dL"),
            < 121 => Gap("Between low (below 120) and normal (from 121) mg/dL"),
            < 200 => new("Normal", ClinicalLevel.Normal, false, "121 – 199 mg/dL"),
            < 240 => new("Borderline", ClinicalLevel.Watch, true, "200 – 239 mg/dL"),
            _ => new("High", ClinicalLevel.High, true, "240 mg/dL or more")
        };
    }

    private static ClinicalCategory Gap(string note) => new(string.Empty, ClinicalLevel.Watch, true, string.Empty, note);

    private static string Normalize(string? testName) =>
        string.Join(' ', (testName ?? string.Empty).ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"\d+(?:[.,]\d+)?")]
    private static partial Regex NumberPattern();
}
