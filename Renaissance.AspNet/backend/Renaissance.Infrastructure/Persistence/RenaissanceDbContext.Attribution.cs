using Microsoft.EntityFrameworkCore;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Infrastructure.Persistence;

/// <summary>
/// Puts the signed-in staff member's username on everything they record, so work can be counted per person.
/// </summary>
public partial class RenaissanceDbContext
{
    private void StampStaff()
    {
        var user = _tenant?.UserName;

        // Restoring a backup puts records back as they were.
        if (string.IsNullOrWhiteSpace(user) || TenantIsolationDisabled)
        {
            return;
        }

        foreach (var entry in ChangeTracker.Entries<AuditEntity>()
                     .Where(e => e.State is EntityState.Added or EntityState.Modified)
                     .ToList())
        {
            var record = entry.Entity;
            if (entry.State == EntityState.Added && Unnamed(record.CreatedBy))
            {
                record.CreatedBy = user;
            }

            if (Unnamed(record.UpdatedBy))
            {
                record.UpdatedBy = user;
            }

            if (record is Referral referral)
            {
                referral.AttendedBy = referral.AttendedBy == "system" ? user : referral.AttendedBy;
                referral.CompletedBy = referral.CompletedBy == "system" ? user : referral.CompletedBy;
            }

            if (record is not PharmacyPrescription prescription)
            {
                continue;
            }

            var added = entry.State == EntityState.Added;
            var dispensed = prescription.Status == DispensationStatus.DISPENSED;
            var wasDispensed = !added
                && entry.OriginalValues.GetValue<DispensationStatus>(nameof(PharmacyPrescription.Status)) == DispensationStatus.DISPENSED;
            if (dispensed && !wasDispensed && prescription is { AncillaryId: not null, DispensedBy: not null })
            {
                // Handed out at Ancillary before it was ordered: the name and time come from that record.
            }
            else if (dispensed && !wasDispensed)
            {
                prescription.DispensedBy = user;
                prescription.DispensedDate = DateTime.UtcNow;
            }
            else if (!dispensed && (added || wasDispensed))
            {
                prescription.DispensedBy = null;
                prescription.DispensedDate = null;
            }
        }
    }

    private static bool Unnamed(string? name) => string.IsNullOrWhiteSpace(name) || name == "system";
}
