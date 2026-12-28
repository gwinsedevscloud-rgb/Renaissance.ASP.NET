using Renaissance.Application.Common;

namespace Renaissance.Web.Helpers;

/// <summary>
/// BMI and blood pressure display for triage. The categories and ranges come from
/// <see cref="Renaissance.Application.Common.ClinicalRanges"/>: Underweight &lt;18.5 | Normal 18.5–24.9 |
/// Overweight 25–29.9 | Obese 30–39.9 | Morbidly obese ≥40. Blood pressure: Low &lt;90/50 | Normal | High &gt;140/90.
/// </summary>
public static class TriageVitalsHelper
{
    public const double BmiGaugeMin = 15d;
    public const double BmiGaugeMax = 45d;

    public static double? CalculateBmi(double? weightKg, double? heightCm) => ClinicalRanges.Bmi(weightKg, heightCm);

    public static string BmiCategory(ClinicalCategory? category) => category?.Label ?? "—";

    public static string BmiRangeLabel(ClinicalCategory? category) =>
        category is null ? string.Empty : $"BMI {category.RangeText.Replace("Less than", "&lt;").Replace(" or more", "+")}";

    public static string BmiCssClass(ClinicalCategory? category) => category?.Label switch
    {
        "Underweight" => "bmi-underweight",
        "Normal" => "bmi-normal",
        "Overweight" => "bmi-overweight",
        "Obese" => "bmi-obese",
        "Morbidly obese" => "bmi-morbid",
        _ => "bmi-empty"
    };

    /// <summary>Maps BMI to a top-semicircle angle (180° = left / 15, 0° = right / 40).</summary>
    public static double BmiNeedleAngle(double? bmi)
    {
        var value = Math.Clamp(bmi ?? BmiGaugeMin, BmiGaugeMin, BmiGaugeMax);
        return 180d - ((value - BmiGaugeMin) / (BmiGaugeMax - BmiGaugeMin)) * 180d;
    }

    /// <summary>is-high, is-low, is-normal or is-empty, from the requirement ranges.</summary>
    public static string BpCssClass(int? systolic, int? diastolic) =>
        ClinicalRanges.ClassifyBloodPressure(systolic, diastolic)?.CssSuffix ?? "is-empty";

    public static string? BpLabel(int? systolic, int? diastolic) =>
        ClinicalRanges.ClassifyBloodPressure(systolic, diastolic)?.Label;

    public static string TempCssClass(double? temp)
    {
        if (temp is null) return "is-empty";
        if (temp >= 38.0) return "is-high";
        if (temp >= 37.3) return "is-elevated";
        if (temp < 36.0) return "is-low";
        return "is-normal";
    }

    public static string PulseCssClass(int? pulse)
    {
        if (pulse is null) return "is-empty";
        if (pulse > 100) return "is-high";
        if (pulse < 60) return "is-low";
        return "is-normal";
    }
}
