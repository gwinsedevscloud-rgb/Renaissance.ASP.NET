using Renaissance.Application.Common;
using Renaissance.Application.DTOs;

namespace Renaissance.Application.Services;

/// <summary>The indicators of the feedback form, worked out from the answers each time the results are opened.</summary>
public static class FeedbackScores
{
    public static List<FeedbackKpiDto> Kpis(IReadOnlyList<Dictionary<string, string>> answers)
    {
        var sections = FeedbackQuestions.Sections.ToDictionary(s => s.Letter, s => s.Questions);
        double? Section(string letter) => Average(sections[letter].Where(q => q.Good is not null).Select(q => Favourable(q, answers)));
        double? One(string key) => Favourable(FeedbackQuestions.All.First(q => q.Key == key), answers);
        var points = sections["B"].SelectMany(q => Points(q, answers)).ToList();
        // Promoters less detractors. The form asks Yes or No, so those are the two groups.
        var nps = One(FeedbackQuestions.Recommend) is { } yes ? yes - (100 - yes) : (double?)null;

        return
        [
            new("satisfaction", "Overall satisfaction", Round(One(FeedbackQuestions.Overall), 1), "%", "Rated the programme Excellent or Good (E1)"),
            new("quality", "Service quality", points.Count == 0 ? null : Math.Round(points.Average(), 2, MidpointRounding.AwayFromZero), "/5", "Average of section B, from 5 (Strongly Agree) to 1 (Strongly Disagree)"),
            new("access", "Accessibility", Round(Section("A"), 1), "%", "Average of an easy location (A2) and a convenient time (A3)"),
            new("effectiveness", "Perceived effectiveness", Round(Section("C"), 1), "%", "Average share of favourable answers in section C"),
            new("nps", "Net Promoter Score", Round(nps, 0), "nps", "Would recommend, less would not (D2). From -100 to +100"),
            new("knowledge", "Improved health knowledge", Round(One(FeedbackQuestions.Knowledge), 1), "%", "Understand their health condition better (C1)"),
            new("again", "Willing to attend again", Round(One(FeedbackQuestions.Again), 1), "%", "Answered Definitely or Probably (C7)")
        ];
    }

    public static List<FeedbackQuestionResultDto> Questions(IReadOnlyList<Dictionary<string, string>> answers)
        => FeedbackQuestions.Sections.SelectMany(section => section.Questions.Where(q => q.Kind != FeedbackKind.Text).Select(q =>
        {
            var given = Given(q, answers).ToList();
            var points = Points(q, answers).ToList();
            var rows = q.Options!.Select(option =>
            {
                var count = given.Count(a => a.Split(FeedbackQuestions.Separator).Contains(option));
                return new FeedbackRowDto(option, count, given.Count == 0 ? 0 : Math.Round(100d * count / given.Count, 1, MidpointRounding.AwayFromZero), q.Good?.Contains(option) == true);
            }).ToList();
            var others = answers.Select(a => a.GetValueOrDefault(q.Key + FeedbackQuestions.OtherSuffix)).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();
            return new FeedbackQuestionResultDto(q.Key, section.Letter, q.Number, q.Label, q.Kind == FeedbackKind.Several, given.Count,
                points.Count == 0 ? null : Math.Round(points.Average(), 2, MidpointRounding.AwayFromZero), rows, others);
        })).ToList();

    /// <summary>The share of people it applied to who gave a favourable answer.</summary>
    private static double? Favourable(FeedbackQuestion question, IReadOnlyList<Dictionary<string, string>> answers)
    {
        var given = Given(question, answers).Where(a => a != FeedbackQuestions.NotApplicable).ToList();
        return given.Count == 0 ? null : 100d * given.Count(a => question.Good!.Contains(a)) / given.Count;
    }

    private static IEnumerable<string> Given(FeedbackQuestion question, IReadOnlyList<Dictionary<string, string>> answers)
        => answers.Select(a => a.GetValueOrDefault(question.Key)).OfType<string>();

    private static IEnumerable<int> Points(FeedbackQuestion question, IReadOnlyList<Dictionary<string, string>> answers)
        => question.Options != FeedbackQuestions.Agreement
            ? []
            : Given(question, answers).Select(a => Array.IndexOf(FeedbackQuestions.Agreement, a)).Where(i => i >= 0).Select(i => 5 - i);

    private static double? Average(IEnumerable<double?> values)
    {
        var known = values.OfType<double>().ToList();
        return known.Count == 0 ? null : known.Average();
    }

    private static double? Round(double? value, int digits) => value is { } v ? Math.Round(v, digits, MidpointRounding.AwayFromZero) : null;
}
