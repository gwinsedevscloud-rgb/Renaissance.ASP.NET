using System.Globalization;
using System.Text;

namespace Renaissance.Application.Common;

/// <summary>
/// Registration rules shared by the server, the web app and the tablet, so all three always agree.
/// The web and tablet projects compile this same file; keep it free of server-only types.
/// </summary>
public static class PatientRules
{
    public const string Years = "Years";
    public const string Months = "Months";

    public static readonly string[] EducationLevels = ["None", "Primary", "Secondary", "Tertiary", "Other"];

    /// <summary>Under 5 is recorded in months, everyone else in years. Returns what is wrong, or null.</summary>
    public static string? AgeProblem(int? age, string? unit)
    {
        if (age is null)
        {
            return "Enter the age.";
        }

        return unit == Months
            ? age switch
            {
                < 0 => "Age cannot be below 0.",
                >= 60 => "60 months or more is 5 years or older. Choose Years and enter the age at the last birthday.",
                _ => null
            }
            : age switch
            {
                < 0 => "Age cannot be below 0.",
                < 5 => "For a child under 5, choose Months and enter the age in completed months.",
                > 120 => "Check the age: it is above 120 years.",
                _ => null
            };
    }

    public static bool IsAdult(int? age, string? unit) => unit != Months && age >= 18;

    /// <summary>Income is kept for adults only, and only when it makes sense.</summary>
    public static decimal? Income(decimal? amount, int? age, string? unit)
        => IsAdult(age, unit) && amount is >= 0 and <= 1_000_000_000 ? decimal.Round(amount.Value) : null;

    /// <summary>False when no name was captured: older tablets send "Patient URUK-0001" or "Patient pending".</summary>
    public static bool IsRealName(string? name)
    {
        var words = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length > 0
            && !(words[0].Equals("Patient", StringComparison.OrdinalIgnoreCase)
                && (words.Length == 1 || words[1] == "pending" || words[1].Any(char.IsDigit)));
    }

    /// <summary>
    /// Whether two registrations look like one person: same sex, and either the same name with the same phone or a
    /// close age, or the same phone and close age with part of the name shared (a spelling difference).
    /// </summary>
    public static bool LooksLikeSamePerson(
        string? name, string? sex, int age, string? ageUnit, string? phone,
        string? otherName, string? otherSex, int otherAge, string? otherAgeUnit, string? otherPhone)
    {
        if (!IsRealName(name) || !IsRealName(otherName) || !string.Equals(sex?.Trim(), otherSex?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var words = NameWords(name);
        var otherWords = NameWords(otherName);
        var shared = words.Intersect(otherWords).Count();
        // "Okon Bassey" and "Bassey Okon Etim" are the same name; one shared word alone is not.
        var sameName = words.SetEquals(otherWords) || (shared >= 2 && shared == Math.Min(words.Count, otherWords.Count));
        var digits = PhoneDigits(phone);
        var samePhone = digits.Length > 0 && digits == PhoneDigits(otherPhone);
        var closeAge = Math.Abs(InMonths(age, ageUnit) - InMonths(otherAge, otherAgeUnit)) <= 12;

        return sameName ? samePhone || closeAge : samePhone && closeAge && shared > 0;
    }

    private static int InMonths(int age, string? unit) => unit == Months ? age : age * 12;

    /// <summary>The last ten digits, so 0803… and +234 803… are the same number.</summary>
    private static string PhoneDigits(string? phone)
    {
        var digits = string.Concat((phone ?? string.Empty).Where(char.IsAsciiDigit));
        return digits.Length < 7 ? string.Empty : digits[^Math.Min(10, digits.Length)..];
    }

    /// <summary>Lower-case words without accents or punctuation: "Ọlá-Ade" gives "ola" and "ade".</summary>
    private static HashSet<string> NameWords(string? name)
    {
        var text = new StringBuilder();
        foreach (var c in (name ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
            {
                text.Append(char.ToLowerInvariant(c));
            }
            else if (c is not ('\'' or '\u2019' or '`') && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                text.Append(' ');
            }
        }

        return [.. text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)];
    }
}
