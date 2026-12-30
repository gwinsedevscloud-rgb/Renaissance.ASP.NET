using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Renaissance.Domain.Entities;

namespace Renaissance.Infrastructure.Persistence;

/// <summary>
/// Keeps each organization's records apart. Query filters limit every read to the signed-in user's
/// organization, and <see cref="EnsureWritesStayInTenant"/> stops writes that reach into another one.
/// A new entity holding patient or outreach data must be added to <see cref="ApplyTenantFilters"/>.
/// </summary>
public partial class RenaissanceDbContext
{
    /// <summary>Only for whole-database work such as backup and restore.</summary>
    public bool TenantIsolationDisabled { get; set; }

    private bool Isolated => !TenantIsolationDisabled && _tenant is { IsolationRequired: true };

    /// <summary>Null for a platform admin or anonymous request, which then matches no organization's records.</summary>
    private Guid? CurrentTenantId => _tenant?.TenantId;

    /// <summary>Front-line staff are further limited to the outreaches they belong to.</summary>
    private bool OutreachLimited => Isolated && _tenant!.OutreachRestricted;

    private List<Guid> VisiblePrograms => _tenant?.VisibleProgramIds.ToList() ?? [];

    private List<Guid> AssignedPrograms => _tenant?.AssignedProgramIds.ToList() ?? [];

    /// <summary>While someone works on HIM, the VF+ patients are left out, and the other way round.</summary>
    private List<Guid> OtherProgrammes => _tenant?.OtherProgrammeIds.ToList() ?? [];

    private void ApplyTenantFilters(ModelBuilder modelBuilder)
    {
        // Patients registered outside any outreach stay visible to everyone in the organization.
        modelBuilder.Entity<Patient>().HasQueryFilter(x => !Isolated || (x.TenantId == CurrentTenantId
            && (!OutreachLimited || x.CareProgramId == null || VisiblePrograms.Contains(x.CareProgramId.Value))
            && (x.CareProgramId == null || !OtherProgrammes.Contains(x.CareProgramId.Value))));
        modelBuilder.Entity<CareProgram>().HasQueryFilter(x => !Isolated || x.TenantId == CurrentTenantId);
        modelBuilder.Entity<FieldDevice>().HasQueryFilter(x => !Isolated || x.TenantId == CurrentTenantId);
        modelBuilder.Entity<CloudConnection>().HasQueryFilter(x => !Isolated || x.TenantId == CurrentTenantId);

        modelBuilder.Entity<OutreachStockItem>().HasQueryFilter(x => !Isolated || (x.CareProgram!.TenantId == CurrentTenantId
            && (!OutreachLimited || VisiblePrograms.Contains(x.CareProgramId))));
        modelBuilder.Entity<OutreachStockMovement>().HasQueryFilter(x => !Isolated || x.StockItem!.CareProgram!.TenantId == CurrentTenantId);
        modelBuilder.Entity<OutreachStockDay>().HasQueryFilter(x => !Isolated || x.StockItem!.CareProgram!.TenantId == CurrentTenantId);
        modelBuilder.Entity<ProgramPatientId>().HasQueryFilter(x => !Isolated || (x.CareProgram!.TenantId == CurrentTenantId
            && (!OutreachLimited || VisiblePrograms.Contains(x.CareProgramId))));
        modelBuilder.Entity<CareProgramStaff>().HasQueryFilter(x => !Isolated || x.CareProgram!.TenantId == CurrentTenantId);
        modelBuilder.Entity<SecondaryOutreachRegistration>().HasQueryFilter(x => !Isolated || (x.CareProgram!.TenantId == CurrentTenantId
            && (!OutreachLimited || AssignedPrograms.Contains(x.CareProgramId))));

        modelBuilder.Entity<Triage>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));
        modelBuilder.Entity<Consultation>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));
        modelBuilder.Entity<DentalConsultation>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));
        modelBuilder.Entity<Laboratory>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));
        modelBuilder.Entity<PharmacyPrescription>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));
        modelBuilder.Entity<Ancillary>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));
        modelBuilder.Entity<Optometrist>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));
        modelBuilder.Entity<Ophthalmologist>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));
        modelBuilder.Entity<ServiceRecord>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));
        modelBuilder.Entity<ProgramDrug>().HasQueryFilter(x => !Isolated || x.CareProgram!.TenantId == CurrentTenantId);
        modelBuilder.Entity<FeedbackLink>().HasQueryFilter(x => !Isolated || x.CareProgram!.TenantId == CurrentTenantId);
        modelBuilder.Entity<FeedbackResponse>().HasQueryFilter(x => !Isolated || x.CareProgram!.TenantId == CurrentTenantId);
        modelBuilder.Entity<FeedbackInvite>().HasQueryFilter(x => !Isolated || x.CareProgram!.TenantId == CurrentTenantId);
        modelBuilder.Entity<Referral>().HasQueryFilter(x => !Isolated || (x.Patient!.TenantId == CurrentTenantId
            && (!OutreachLimited || x.Patient.CareProgramId == null || VisiblePrograms.Contains(x.Patient.CareProgramId.Value))
            && (x.Patient.CareProgramId == null || !OtherProgrammes.Contains(x.Patient.CareProgramId.Value))));

        // Tablet sync rows carry no organization of their own; they belong to whoever can see the record they point at.
        // The sets used below are themselves filtered.
        modelBuilder.Entity<FieldSyncReceipt>().HasQueryFilter(x => !Isolated
            || Patients.Any(r => r.Id == x.ServerId)
            || Triages.Any(r => r.Id == x.ServerId)
            || Laboratories.Any(r => r.Id == x.ServerId)
            || Consultations.Any(r => r.Id == x.ServerId)
            || PharmacyPrescriptions.Any(r => r.Id == x.ServerId)
            || DentalConsultations.Any(r => r.Id == x.ServerId)
            || Optometrists.Any(r => r.Id == x.ServerId)
            || Ancillaries.Any(r => r.Id == x.ServerId)
            || ServiceRecords.Any(r => r.Id == x.ServerId)
            || SecondaryOutreachRegistrations.Any(r => r.Id == x.ServerId));
        modelBuilder.Entity<FieldForwardOutbox>().HasQueryFilter(x => !Isolated
            || Patients.Any(r => r.Id == x.LanServerId)
            || Triages.Any(r => r.Id == x.LanServerId)
            || Laboratories.Any(r => r.Id == x.LanServerId)
            || Consultations.Any(r => r.Id == x.LanServerId)
            || PharmacyPrescriptions.Any(r => r.Id == x.LanServerId)
            || DentalConsultations.Any(r => r.Id == x.LanServerId)
            || Optometrists.Any(r => r.Id == x.LanServerId)
            || Ophthalmologists.Any(r => r.Id == x.LanServerId)
            || Ancillaries.Any(r => r.Id == x.LanServerId)
            || ServiceRecords.Any(r => r.Id == x.LanServerId)
            || SecondaryOutreachRegistrations.Any(r => r.Id == x.LanServerId));
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampStaff();
        EnsureWritesStayInTenant();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampStaff();
        EnsureWritesStayInTenant();

        // Startup seeding and whole-database restore move records without giving anything out.
        var stockUse = Isolated ? CollectStockUse() : [];
        if (stockUse.Count == 0)
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        // The record and its stock change are saved together or not at all.
        if (Database.CurrentTransaction is not null)
        {
            await ApplyStockUseAsync(stockUse, cancellationToken);
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        await ApplyStockUseAsync(stockUse, cancellationToken);
        var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return saved;
    }

    private void EnsureWritesStayInTenant()
    {
        if (!Isolated)
        {
            return;
        }

        var changes = ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        foreach (var entry in changes)
        {
            // Sent by people who are not signed in. The secret link they used has already shown which outreach it is for.
            if (entry is { State: EntityState.Added, Entity: FeedbackResponse })
            {
                continue;
            }

            if ((entry.Entity is Patient patient && patient.TenantId != CurrentTenantId)
                || (entry.Entity is CareProgram program && program.TenantId != CurrentTenantId)
                || (entry.Entity is FieldDevice device && device.TenantId != CurrentTenantId))
            {
                throw new InvalidOperationException("This record belongs to another organization.");
            }

            if (NewReference(entry, "PatientId") is Guid patientId
                && !IsBeingAdded<Patient>(p => p.Id == patientId)
                && !Patients.Any(p => p.Id == patientId))
            {
                throw new InvalidOperationException("Patient not found.");
            }

            if (NewReference(entry, "CareProgramId") is Guid programId
                && !IsBeingAdded<CareProgram>(p => p.Id == programId))
            {
                if (!CarePrograms.Any(p => p.Id == programId))
                {
                    throw new InvalidOperationException("Care program not found.");
                }

                if (OutreachLimited && !VisiblePrograms.Contains(programId))
                {
                    throw new InvalidOperationException("You are not part of this outreach.");
                }
            }
        }
    }

    /// <summary>The id an entry starts pointing at in this save, or null if the reference is not being set.</summary>
    private static Guid? NewReference(EntityEntry entry, string propertyName)
    {
        if (entry.State == EntityState.Deleted || entry.Metadata.FindProperty(propertyName) is null)
        {
            return null;
        }

        var property = entry.Property(propertyName);
        return entry.State == EntityState.Added || property.IsModified ? property.CurrentValue as Guid? : null;
    }

    private bool IsBeingAdded<T>(Func<T, bool> match) where T : class
        => ChangeTracker.Entries<T>().Any(e => e.State == EntityState.Added && match(e.Entity));
}
