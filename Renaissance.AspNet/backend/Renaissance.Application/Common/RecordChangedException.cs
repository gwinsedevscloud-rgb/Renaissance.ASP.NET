using Renaissance.Domain.Entities;

namespace Renaissance.Application.Common;

/// <summary>Someone else saved the record after this person opened it, so nothing was saved over it.</summary>
public class RecordChangedException(string message) : Exception(message)
{
    public const string UnknownPerson =
        "Someone else changed this record while you were working on it, so your changes were not saved. "
        + "Open the record again to see the latest, then make your changes.";

    /// <param name="seen">The record's last change when it was opened. Null when the caller does not send it.</param>
    public static void ThrowIfChanged(AuditEntity record, DateTime? seen)
    {
        if (seen is null || record.UpdatedDate == seen)
        {
            return;
        }

        var name = record.UpdatedBy?.Split('|')[0];
        throw new RecordChangedException(string.IsNullOrWhiteSpace(name) || name == "system"
            ? UnknownPerson
            : $"{name} changed this record while you were working on it, so your changes were not saved. "
              + "Open the record again to see the latest, then make your changes.");
    }
}
