using Microsoft.EntityFrameworkCore;
using Renaissance.Domain.Entities;

namespace Renaissance.Application.Common.Interfaces;

public interface IApplicationDbContext
{
    DbSet<Patient> Patients { get; }
    DbSet<Triage> Triages { get; }
    DbSet<Consultation> Consultations { get; }
    DbSet<DentalConsultation> DentalConsultations { get; }
    DbSet<Laboratory> Laboratories { get; }
    DbSet<PharmacyPrescription> PharmacyPrescriptions { get; }
    DbSet<Ancillary> Ancillaries { get; }
    DbSet<Optometrist> Optometrists { get; }
    DbSet<Ophthalmologist> Ophthalmologists { get; }
    DbSet<ServiceRecord> ServiceRecords { get; }
    DbSet<ProgramDrug> ProgramDrugs { get; }
    DbSet<FeedbackLink> FeedbackLinks { get; }
    DbSet<FeedbackResponse> FeedbackResponses { get; }
    DbSet<FeedbackInvite> FeedbackInvites { get; }
    DbSet<Referral> Referrals { get; }
    DbSet<ReferralNotificationRead> ReferralNotificationReads { get; }
    DbSet<ClientNumberSequence> ClientNumberSequences { get; }
    DbSet<Tenant> Tenants { get; }
    DbSet<TenantLogo> TenantLogos { get; }
    DbSet<AppUser> Users { get; }
    DbSet<AppRole> Roles { get; }
    DbSet<RoleModuleAccess> RoleModuleAccess { get; }
    DbSet<UserModuleAccess> UserModuleAccess { get; }
    DbSet<HospitalSettings> HospitalSettings { get; }
    DbSet<HospitalModuleConfig> HospitalModuleConfigs { get; }
    DbSet<ModuleReferralLink> ModuleReferralLinks { get; }
    DbSet<CareProgram> CarePrograms { get; }
    DbSet<ProgramPatientId> ProgramPatientIds { get; }
    DbSet<CareProgramStaff> CareProgramStaff { get; }
    DbSet<OutreachStockItem> OutreachStockItems { get; }
    DbSet<OutreachStockMovement> OutreachStockMovements { get; }
    DbSet<OutreachStockDay> OutreachStockDays { get; }
    bool AllowStockShortfall { get; set; }
    DateTime? StockUsedAtUtc { get; set; }
    void MarkStockChanged();
    DbSet<SecondaryOutreachRegistration> SecondaryOutreachRegistrations { get; }
    DbSet<FieldSyncReceipt> FieldSyncReceipts { get; }
    DbSet<FieldDevice> FieldDevices { get; }
    DbSet<FieldForwardOutbox> FieldForwardOutboxes { get; }
    DbSet<CloudConnection> CloudConnections { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="operation"/> as an isolated unit of work in one database transaction: on failure
    /// everything is rolled back, and afterwards all tracked entities are detached so nothing leaks into the next unit.
    /// </summary>
    Task<T> ExecuteAtomicAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default);
}
