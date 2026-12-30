namespace Renaissance.Application.DTOs;

// The web app compiles this same file: keep it free of server-only types.

/// <summary>What somebody opening the link sees. Nothing about patients or staff.</summary>
public sealed record PublicFeedbackDto(string Outreach, string? Location, DateTime StartDate, DateTime EndDate, bool Open);

/// <param name="Id">Made with the form, so that sending it twice counts once.</param>
public sealed record SendFeedbackRequest(Guid Id, string? PatientNumber, Dictionary<string, string>? Answers);

/// <param name="Result">sent, already (that patient number has answered before), closed or incomplete.</param>
public sealed record SendFeedbackResult(string Result, List<string> Missing);

public sealed record FeedbackOutreachDto(
    Guid Id, string Name, string Programme, bool Ended, string? Location, DateTime StartDate, DateTime EndDate, int Responses);

/// <param name="Email">Whether this server can send email.</param>
/// <param name="ToSend">Patients with a usable phone number who have neither been sent the form nor answered.</param>
public sealed record FeedbackLinkDto(
    Guid CareProgramId, string Outreach, string Token, bool Open, bool Email, int Patients, int Sent, int Responses, int ToSend);

/// <param name="Phone">Digits only, with the country code. Null when the patient has no usable number.</param>
public sealed record FeedbackPatientDto(Guid Id, string Number, string Name, string? Phone, bool Sent, bool Answered);

public sealed record FeedbackPatientsDto(int Total, List<FeedbackPatientDto> Patients);

public sealed record FeedbackPhonesDto(DateTime AsOf, List<string> Phones);

public sealed record FeedbackEmailRequest(List<string>? Addresses);

public sealed record FeedbackEmailResult(int Sent, List<string> Problems);

/// <param name="Unit">%, /5 or nps.</param>
/// <param name="Value">Null while nobody has answered.</param>
public sealed record FeedbackKpiDto(string Key, string Title, double? Value, string Unit, string How);

public sealed record FeedbackRowDto(string Label, int Count, double Percent, bool Good);

/// <param name="Average">Out of 5, for questions answered from Strongly Agree to Strongly Disagree.</param>
public sealed record FeedbackQuestionResultDto(
    string Key, string Section, string Number, string Label, bool Several, int Answered, double? Average, List<FeedbackRowDto> Rows, List<string> Others);

public sealed record FeedbackCommentDto(string Text, DateTime At, string Outreach);

public sealed record FeedbackCommentsDto(string Number, string Label, int Count, List<FeedbackCommentDto> Newest);

public sealed record FeedbackResultsDto(
    int Responses, int Registered, DateTime? Last, List<FeedbackKpiDto> Kpis, List<FeedbackQuestionResultDto> Questions, List<FeedbackCommentsDto> Comments);
