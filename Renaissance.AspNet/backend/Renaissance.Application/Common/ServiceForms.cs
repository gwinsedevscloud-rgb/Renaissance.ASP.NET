using System.Globalization;

namespace Renaissance.Application.Common;

public enum FormFieldKind { YesNo, Choice, Number, Date, Text, LongText }

/// <param name="Key">Name the answer is stored under. Never change it once records exist.</param>
/// <param name="WhenKey">Ask only when that other field was answered with <paramref name="WhenValue"/>.</param>
public sealed record FormField(
    string Key, string Label, FormFieldKind Kind, string[]? Options = null, bool Required = false, bool WomenOnly = false,
    string? WhenKey = null, string? WhenValue = null, int Min = 0, int Max = 999, string? Unit = null);

/// <param name="Module">The service point's module name.</param>
/// <param name="Slug">The service point's address in the web app and on the tablet.</param>
public sealed record ServiceForm(string Module, string Title, string Intro, string Slug, string Icon, FormField[] Fields);

/// <summary>
/// The questions asked at MedReach service points that share one form screen. The server, the web app and the tablet
/// compile this same file: a new question, or a whole new service point, is added here once.
/// Keep it free of server-only types.
/// </summary>
public static class ServiceForms
{
    public const string Yes = "Yes";
    public const string No = "No";
    public const string Others = "Others";
    public const string AncillaryModule = "Ancillary";

    public const string Condoms = "condoms";
    public const string Dewormed = "dewormed";
    public const string NetGiven = "net";

    private static FormField Other(string of) => new(of + "Other", "Please specify", FormFieldKind.Text, Required: true, WhenKey: of, WhenValue: Others);

    private static readonly FormField[] Referral =
    [
        new("referred", "Referred for further investigation or treatment?", FormFieldKind.YesNo, Required: true),
        new("referredTo", "Referred to", FormFieldKind.Text, WhenKey: "referred", WhenValue: Yes)
    ];

    /// <summary>Service points whose records are kept as answers to these questions.</summary>
    public static readonly ServiceForm[] All =
    [
        new("CancerCare", "Cancer Care", "Screening findings and referral", "cancer-care", "bi-clipboard2-heart",
        [
            new("lmp", "Last menstrual period (LMP)", FormFieldKind.Date, WomenOnly: true),
            new("parity", "Parity (number of births)", FormFieldKind.Number, WomenOnly: true, Max: 25),
            new("breast", "Breast examination result", FormFieldKind.Choice,
            [
                "Normal", "Left breast lump", "Right breast lump", "Lumps in both breasts", "Left breast galactorrhoea",
                "Right breast galactorrhoea", "Galactorrhoea in both breasts", "Not done", Others
            ], Required: true),
            Other("breast"),
            new("mammogram", "Referred for mammogram?", FormFieldKind.YesNo),
            new("cervix", "Cervical visual examination", FormFieldKind.Choice,
                ["Squamocolumnar junction seen", "Cervical polyp", "Cervicitis", "Growth", "Not done", Others], WomenOnly: true),
            Other("cervix"),
            new("acetic", "Finding one minute after 5% acetic acid", FormFieldKind.Choice,
                ["Negative", "Positive", "Positive, invasive carcinoma", "Not done", Others], WomenOnly: true),
            Other("acetic"),
            new("papSmear", "Pap smear done?", FormFieldKind.YesNo, WomenOnly: true),
            new("cryotherapy", "Cryotherapy done?", FormFieldKind.YesNo, WomenOnly: true),
            new("action", "Action taken", FormFieldKind.Choice,
            [
                "Repeat screening in 6 months", "Drugs for cervicitis, follow up after 6 months", "Referred for cryotherapy",
                "Referred for staging and treatment", "None needed", Others
            ]),
            Other("action"),
            .. Referral,
            new("remark", "Comments", FormFieldKind.LongText)
        ]),
        new("PostEyeSurgery", "Post Eye Surgery", "Surgery performed and referral", "post-eye-surgery", "bi-bandaid",
        [
            new("surgery", "Surgery performed", FormFieldKind.Choice,
                ["Cataract", "Pterygium", "Cataract and pterygium", Others], Required: true),
            Other("surgery"),
            new("eye", "Which eye?", FormFieldKind.Choice, ["Right eye", "Left eye", "Both"], Required: true),
            new("surgeryDate", "Date of surgery", FormFieldKind.Date),
            new("contact", "Phone of patient or caregiver", FormFieldKind.Text),
            .. Referral,
            new("remark", "Comments", FormFieldKind.LongText)
        ]),
        new("Ecg", "ECG Screening", "Heart tracing result and referral", "ecg", "bi-heart-pulse",
        [
            new("rate", "Heart rate", FormFieldKind.Number, Min: 20, Max: 300, Unit: "beats per minute"),
            new("rhythm", "Rhythm", FormFieldKind.Choice, ["Regular", "Irregular"]),
            new("result", "ECG result", FormFieldKind.Choice, ["Normal", "Abnormal", "Could not be read"], Required: true),
            new("finding", "What was found", FormFieldKind.LongText, Required: true, WhenKey: "result", WhenValue: "Abnormal"),
            .. Referral,
            new("remark", "Comments", FormFieldKind.LongText)
        ])
    ];

    /// <summary>What MedReach gives out at Ancillary. Kept in the ancillary record, not as answers.</summary>
    public static readonly ServiceForm Ancillary = new(AncillaryModule, "Ancillary", "Condoms, deworming and nets given", "ancillary", "bi-bandaid",
    [
        new(Condoms, "Condoms given (number)", FormFieldKind.Number, Max: 500),
        new(Dewormed, "Deworming tablet given?", FormFieldKind.YesNo),
        new(NetGiven, "Insecticide-treated net given?", FormFieldKind.YesNo)
    ]);

    /// <summary>Ancillary in Health-in-Motion, where condoms and nets are prescribed and given at the Pharmacy.</summary>
    public static readonly ServiceForm AncillaryHim = Ancillary with
    {
        Intro = "Deworming. Condoms and nets are prescribed in Consultation and given at the Pharmacy",
        Fields = [.. Ancillary.Fields.Where(f => f.Key == Dewormed)]
    };

    /// <summary>Extra eye and dental choices for MedReach, from the forms its teams already use.</summary>
    public static readonly string[] EyeSurgeries = ["Cataract", "Pterygium", "Glaucoma", Others];
    public static readonly string[] SurgeryRefusalReasons =
        ["Medical reasons", "Religious beliefs", "Fear or anxiety", "Family decision", "Prefers another treatment", Others];
    /// <summary>Treatments that are not medicines: medicines are prescribed from the drug list.</summary>
    public static readonly string[] CareTreatments =
        ["Low-salt diet counselling", "Oral rehydration therapy", "Pain control and hydration", "Rest and fluids", "Wound care"];
    public const string Toothpaste = "Toothpaste";
    public const string Haemoglobin = "Haemoglobin (Hb)";

    public static ServiceForm? Find(string? module) => All.FirstOrDefault(f => f.Module == module);

    public static ServiceForm? FindSlug(string? slug)
        => All.Append(Ancillary).FirstOrDefault(f => string.Equals(f.Slug, slug, StringComparison.OrdinalIgnoreCase));

    public static bool IsShown(FormField field, IReadOnlyDictionary<string, string> answers, string? sex)
        => (!field.WomenOnly || !string.Equals(sex?.Trim(), "Male", StringComparison.OrdinalIgnoreCase))
           && (field.WhenKey is null || answers.GetValueOrDefault(field.WhenKey) == field.WhenValue);

    /// <summary>Keeps only answers to questions that apply, tidied. <paramref name="problem"/> says what must be corrected.</summary>
    public static Dictionary<string, string> Clean(
        ServiceForm form, IReadOnlyDictionary<string, string> answers, string? sex, DateTime today, out string? problem)
    {
        problem = null;
        var kept = new Dictionary<string, string>();
        foreach (var field in form.Fields)
        {
            // Checked against the answers kept so far, so a follow-up to a dropped question is dropped too.
            if (!IsShown(field, kept, sex))
            {
                continue;
            }

            var answer = answers.GetValueOrDefault(field.Key)?.Trim() ?? string.Empty;
            if (answer.Length == 0)
            {
                problem ??= field.Required ? $"{field.Label}: please answer this." : null;
                continue;
            }

            problem ??= Problem(field, answer, today);
            kept[field.Key] = answer;
        }

        if (problem is null && kept.Values.All(v => v is No or "0"))
        {
            problem = "Nothing has been filled in yet.";
        }

        return kept;
    }

    private static string? Problem(FormField field, string answer, DateTime today)
    {
        switch (field.Kind)
        {
            case FormFieldKind.YesNo when answer is not (Yes or No):
            case FormFieldKind.Choice when field.Options?.Contains(answer) != true:
                return $"{field.Label}: choose one of the answers shown.";
            case FormFieldKind.Number when !int.TryParse(answer, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                                           || number < field.Min || number > field.Max:
                return $"{field.Label}: enter a whole number from {field.Min} to {field.Max}.";
            case FormFieldKind.Date when !DateTime.TryParseExact(answer, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                                         || date > today.Date.AddDays(1) || date < today.Date.AddYears(-100):
                return $"{field.Label}: enter a date that is not in the future.";
            case FormFieldKind.Text when answer.Length > 200:
            case FormFieldKind.LongText when answer.Length > 2000:
                return $"{field.Label}: this is too long.";
            default:
                return null;
        }
    }

    /// <summary>One answer as people read it: dates as 5 Mar 2027 and "Others" replaced by what was specified.</summary>
    public static string Display(FormField field, IReadOnlyDictionary<string, string> answers)
    {
        var answer = answers.GetValueOrDefault(field.Key) ?? string.Empty;
        if (answer == Others && answers.GetValueOrDefault(field.Key + "Other") is { Length: > 0 } other)
        {
            return other;
        }

        return field.Kind == FormFieldKind.Date
               && DateTime.TryParseExact(answer, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.ToString("d MMM yyyy", CultureInfo.InvariantCulture)
            : answer;
    }

    /// <summary>The first answers in one line, for lists.</summary>
    public static string Summary(ServiceForm form, IReadOnlyDictionary<string, string> answers, int count = 3)
        => string.Join(" · ", form.Fields
            .Where(f => f.Label != "Please specify" && answers.ContainsKey(f.Key))
            .OrderByDescending(f => f.Required && f.Key != "referred")
            .Take(count)
            .Select(f => $"{f.Label.TrimEnd('?')}: {Display(f, answers)}"));

    // ----- Which stock items are used up when these are given out -----

    public static bool IsCondom(string? item) => item?.Contains("condom", StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsDewormer(string? item)
        => item is not null && new[] { "deworm", "albendazole", "mebendazole" }.Any(w => item.Contains(w, StringComparison.OrdinalIgnoreCase));
}
