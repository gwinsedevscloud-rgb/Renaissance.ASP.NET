namespace Renaissance.Domain.Entities;

/// <summary>The address of an outreach's feedback form. One for each outreach, made the first time it is needed.</summary>
public class FeedbackLink
{
    public Guid CareProgramId { get; set; }
    public CareProgram? CareProgram { get; set; }

    /// <summary>The last part of the address. Cannot be guessed.</summary>
    public string Token { get; set; } = string.Empty;
    public bool IsOpen { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>One person's answers. The questions are defined in FeedbackQuestions.</summary>
public class FeedbackResponse
{
    public Guid Id { get; set; }
    public Guid CareProgramId { get; set; }
    public CareProgram? CareProgram { get; set; }

    /// <summary>"Identifier no" on the form, as the person typed it. Usually their patient number, and often empty.</summary>
    public string? PatientNumber { get; set; }
    public Dictionary<string, string> Answers { get; set; } = [];
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>Remembers that a patient was sent the form, so that nobody is asked twice.</summary>
public class FeedbackInvite
{
    public Guid CareProgramId { get; set; }
    public CareProgram? CareProgram { get; set; }

    /// <summary>Not tied to the patient table, so that restoring a backup of the patients keeps working.</summary>
    public Guid PatientId { get; set; }
    public DateTime SentAtUtc { get; set; }
    public string? SentBy { get; set; }
}
