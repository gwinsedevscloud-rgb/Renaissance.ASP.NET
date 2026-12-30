using ClosedXML.Excel;
using Renaissance.Application.Common;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;

namespace Renaissance.Infrastructure.Services;

/// <summary>The feedback results as an Excel file: the indicators, the totals of each question, and every answer.</summary>
public static class FeedbackWorkbook
{
    public static byte[] Build(string outreach, FeedbackResultsDto results, IReadOnlyList<FeedbackAnswerRow> answers)
    {
        using var workbook = new XLWorkbook();

        var summary = workbook.AddWorksheet("Indicators");
        summary.Cell(1, 1).Value = "Outreach";
        summary.Cell(1, 2).Value = Text(outreach);
        summary.Cell(2, 1).Value = "People who answered";
        summary.Cell(2, 2).Value = results.Responses;
        Header(summary, 4, "Indicator", "Score", "Unit", "How it is worked out");
        var row = 5;
        foreach (var kpi in results.Kpis)
        {
            summary.Cell(row, 1).Value = kpi.Title;
            if (kpi.Value is { } value)
            {
                summary.Cell(row, 2).Value = value;
            }

            summary.Cell(row, 3).Value = kpi.Unit switch { "/5" => "out of 5", "nps" => "from -100 to +100", _ => "%" };
            summary.Cell(row++, 4).Value = kpi.How;
        }

        var totals = workbook.AddWorksheet("Question totals");
        Header(totals, 1, "Question", "Text", "Answer", "People", "Percent");
        row = 2;
        foreach (var question in results.Questions)
        {
            foreach (var answer in question.Rows)
            {
                totals.Cell(row, 1).Value = question.Section + question.Number;
                totals.Cell(row, 2).Value = question.Label;
                totals.Cell(row, 3).Value = answer.Label;
                totals.Cell(row, 4).Value = answer.Count;
                totals.Cell(row++, 5).Value = answer.Percent;
            }
        }

        var all = workbook.AddWorksheet("All answers");
        var questions = FeedbackQuestions.Sections.SelectMany(s => s.Questions.Select(q => (Title: $"{s.Letter}{q.Number} {q.Label}", Question: q))).ToList();
        Header(all, 1, ["Outreach", "Date and time", "Identifier no", .. questions.Select(q => q.Title)]);
        row = 2;
        foreach (var answer in answers)
        {
            all.Cell(row, 1).Value = Text(answer.Outreach);
            all.Cell(row, 2).Value = NigeriaTime.From(answer.At).ToString("yyyy-MM-dd HH:mm");
            all.Cell(row, 3).Value = Text(answer.PatientNumber ?? "");
            var column = 4;
            foreach (var (_, question) in questions)
            {
                var value = string.Join(", ", (answer.Answers.GetValueOrDefault(question.Key) ?? "").Split(FeedbackQuestions.Separator));
                if (question.Kind == FeedbackKind.Text)
                {
                    value = answer.Answers.GetValueOrDefault(question.Key) ?? "";
                }
                else if (answer.Answers.GetValueOrDefault(question.Key + FeedbackQuestions.OtherSuffix) is { } other)
                {
                    value += $": {other}";
                }

                all.Cell(row, column++).Value = Text(value);
            }

            row++;
        }

        foreach (var sheet in workbook.Worksheets)
        {
            sheet.Columns().AdjustToContents(1, Math.Min(row, 200), 10, 60);
        }

        summary.Cell(1, 1).Style.Font.Bold = summary.Cell(2, 1).Style.Font.Bold = true;
        totals.SheetView.FreezeRows(1);
        all.SheetView.FreezeRows(1);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>Written by strangers: keep it plain text so that Excel never treats it as a formula.</summary>
    private static string Text(string value) => new(value.Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray());

    private static void Header(IXLWorksheet sheet, int row, params string[] titles)
    {
        for (var i = 0; i < titles.Length; i++)
        {
            sheet.Cell(row, i + 1).Value = titles[i];
        }

        var range = sheet.Range(row, 1, row, titles.Length);
        range.Style.Font.Bold = true;
        range.Style.Font.FontColor = XLColor.White;
        range.Style.Fill.BackgroundColor = XLColor.FromHtml("#0B8F4E");
    }
}
