using Renaissance.Application.DTOs;

namespace Renaissance.Application.Common;

/// <summary>The patient looks already registered in this programme. Nothing was saved; a person must decide.</summary>
public class PossibleDuplicateException(List<PatientMatchDto> matches) : InvalidOperationException(
    $"This patient looks already registered as {matches[0].FullName} ({matches[0].ClientNumber}).")
{
    public List<PatientMatchDto> Matches { get; } = matches;
}
