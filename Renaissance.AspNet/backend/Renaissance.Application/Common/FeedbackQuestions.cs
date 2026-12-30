namespace Renaissance.Application.Common;

public enum FeedbackKind { One, Several, Text }

/// <param name="Key">Name the answer is stored under. Never change it once answers exist.</param>
/// <param name="Good">The answers that count as favourable in the indicators.</param>
/// <param name="WhenKey">Ask only when that other question was answered Yes.</param>
public sealed record FeedbackQuestion(
    string Key, string Number, string Label, FeedbackKind Kind, string[]? Options = null, string[]? Good = null, string? WhenKey = null)
{
    /// <summary>Questions that are tapped, not written, need an answer. "Tick all that apply" may be left empty.</summary>
    public bool Required => Kind == FeedbackKind.One;
}

public sealed record FeedbackSection(string Letter, string Title, FeedbackQuestion[] Questions);

/// <summary>
/// The "Feedback for Post-Intervention Evaluation" form of MedReach outreaches. The server and the web app compile this
/// same file. Keep it free of server-only types.
/// </summary>
public static class FeedbackQuestions
{
    public const string Yes = "Yes";
    public const string No = "No";
    public const string NotApplicable = "Not Applicable";
    public const string Other = "Other";
    public const string OtherSuffix = "Other";
    public const char Separator = '|';
    public const int MaxText = 1000;
    public const int MaxOther = 200;
    public const int MaxNumber = 50;

    public const string Heard = "heard";
    public const string Access = "access";
    public const string Time = "time";
    public const string Knowledge = "knowledge";
    public const string Again = "again";
    public const string Recommend = "recommend";
    public const string Overall = "overall";

    public const string Intro =
        "Thank you for participating in this health programme. Your feedback will help improve future health services in the community. All responses will be treated confidentially.";

    private static readonly string[] YesNo = [Yes, No];
    private static readonly string[] YesNoNa = [Yes, No, NotApplicable];
    private static readonly string[] OnlyYes = [Yes];

    /// <summary>From best to worst: worth 5 points down to 1.</summary>
    public static readonly string[] Agreement = ["Strongly Agree", "Agree", "Neutral", "Disagree", "Strongly Disagree"];

    private static readonly string[] Agrees = ["Strongly Agree", "Agree"];

    public static readonly FeedbackSection[] Sections =
    [
        new("A", "Awareness and Accessibility",
        [
            new(Heard, "1", "How did you hear about the programme?", FeedbackKind.One,
                ["Community leaders", "Religious centres", "Friends/family", "Health workers", "Social media", Other]),
            new(Access, "2", "Was the programme location easy to access?", FeedbackKind.One,
                ["Very easy", "Easy", "Difficult", "Very difficult"], ["Very easy", "Easy"]),
            new(Time, "3", "Was the programme conducted at a convenient time?", FeedbackKind.One, YesNo, OnlyYes)
        ]),
        new("B", "Quality of health intervention",
        [
            new("waiting", "1", "Waiting time was reasonable", FeedbackKind.One, Agreement, Agrees),
            new("clean", "2", "The environment was clean and organized", FeedbackKind.One, Agreement, Agrees),
            new("courteous", "3", "Health workers were courteous and respectful", FeedbackKind.One, Agreement, Agrees),
            new("satisfied", "4", "I was satisfied with the service received", FeedbackKind.One, Agreement, Agrees)
        ]),
        new("C", "Effectiveness and Benefits of programme",
        [
            new(Knowledge, "1", "Did the programme help you better understand your health condition?", FeedbackKind.One, YesNo, OnlyYes),
            // Finding a problem is neither good nor bad, so it has no favourable answer.
            new("problems", "2", "Were any health problems identified during the programme?", FeedbackKind.One, YesNo),
            new("informed", "3", "If yes, were you adequately informed about the findings?", FeedbackKind.One, YesNoNa, OnlyYes, WhenKey: "problems"),
            new("treated", "4", "Did you receive medications or treatment for your condition?", FeedbackKind.One, YesNoNa, OnlyYes),
            new("improve", "5", "Do you believe the service provided will improve your health or wellbeing?", FeedbackKind.One, Agreement, Agrees),
            new("action", "6", "Have you taken any action based on advice received during the programme?", FeedbackKind.One, YesNo, OnlyYes),
            new(Again, "7", "Would you seek similar services again if provided?", FeedbackKind.One,
                ["Definitely", "Probably", "Not sure", "Probably not", "Definitely not"], ["Definitely", "Probably"])
        ]),
        new("D", "Community Impact",
        [
            new("needs", "1", "Do you think this programme addressed important health needs in your community?", FeedbackKind.One, Agreement, Agrees),
            new(Recommend, "2", "Would you recommend future health interventions like this to your family and friends?", FeedbackKind.One, YesNo, OnlyYes),
            new("services", "3", "Which services would you most like to see included in future health intervention?", FeedbackKind.Several,
            [
                "Maternal and child health services", "Immunization", "Hypertension screening", "Diabetes screening",
                "Specialist consultations", "Mental health services", "Family planning", Other
            ])
        ]),
        new("E", "Overall Satisfaction",
        [
            new(Overall, "1", "Overall, how would you rate this health intervention?", FeedbackKind.One,
                ["Excellent", "Good", "Fair", "Poor"], ["Excellent", "Good"]),
            new("liked", "2", "What did you like most about the health intervention?", FeedbackKind.Text),
            new("challenges", "3", "What challenges did you experience during the programme?", FeedbackKind.Text),
            new("improvements", "4", "What improvements would you recommend for future health interventions?", FeedbackKind.Text),
            new("comments", "5", "Any additional comments?", FeedbackKind.Text)
        ])
    ];

    public static IEnumerable<FeedbackQuestion> All => Sections.SelectMany(s => s.Questions);

    public static bool IsAsked(FeedbackQuestion question, IReadOnlyDictionary<string, string> answers)
        => question.WhenKey is null || answers.GetValueOrDefault(question.WhenKey) == Yes;

    /// <summary>Keeps only what the form asks for, and names the questions still to be answered, such as "A2".</summary>
    public static (Dictionary<string, string> Answers, List<string> Missing) Clean(IReadOnlyDictionary<string, string>? given)
    {
        var raw = given ?? new Dictionary<string, string>();
        var answers = new Dictionary<string, string>();
        var missing = new List<string>();
        foreach (var section in Sections)
        {
            foreach (var question in section.Questions)
            {
                if (!IsAsked(question, answers))
                {
                    continue;
                }

                var text = (raw.GetValueOrDefault(question.Key) ?? string.Empty).Trim();
                if (question.Kind == FeedbackKind.Text)
                {
                    text = Cut(text, MaxText);
                }
                else
                {
                    var picked = question.Kind == FeedbackKind.Several ? text.Split(Separator) : [text];
                    text = string.Join(Separator, question.Options!.Where(picked.Contains));
                    if (text.Split(Separator).Contains(Other) && Cut((raw.GetValueOrDefault(question.Key + OtherSuffix) ?? "").Trim(), MaxOther) is { Length: > 0 } other)
                    {
                        answers[question.Key + OtherSuffix] = other;
                    }
                }

                if (text.Length > 0)
                {
                    answers[question.Key] = text;
                }
                else if (question.Required)
                {
                    missing.Add(section.Letter + question.Number);
                }
            }
        }

        return (answers, missing);
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd();

    /// <summary>
    /// A phone number the way WhatsApp and text messages need it, digits only with the country code, or null when it cannot be one.
    /// A number without a country code is taken to be Nigerian.
    /// </summary>
    public static string? PhoneFor(string? phone)
    {
        var text = (phone ?? string.Empty).Trim();
        var digits = string.Concat(text.Where(char.IsAsciiDigit));
        if (digits.StartsWith("00", StringComparison.Ordinal))
        {
            digits = digits[2..];
        }
        else if (digits.StartsWith("2340", StringComparison.Ordinal))
        {
            digits = "234" + digits[4..];
        }
        else if (digits.Length == 11 && digits[0] == '0' && !text.StartsWith('+'))
        {
            digits = "234" + digits[1..];
        }
        else if (digits.Length == 10 && digits[0] is '7' or '8' or '9' && !text.StartsWith('+'))
        {
            digits = "234" + digits;
        }

        return digits.StartsWith("234", StringComparison.Ordinal)
            ? digits.Length == 13 ? digits : null
            : digits.Length is >= 11 and <= 15 && digits[0] != '0' ? digits : null;
    }

    /// <summary>The message people get with the link.</summary>
    public static string Message(string outreach, string link)
        => $"Thank you for taking part in {outreach}. Please tell us how it went. It takes about 3 minutes and your answers are confidential: {link}";
}
