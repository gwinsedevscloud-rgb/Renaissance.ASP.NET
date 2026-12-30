using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Infrastructure.Persistence;

public partial class RenaissanceDbContext : DbContext, IApplicationDbContext
{
    public async Task<T> ExecuteAtomicAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await operation(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            ChangeTracker.Clear();
        }
    }

    private readonly ITenantContext? _tenant;

    public RenaissanceDbContext(DbContextOptions<RenaissanceDbContext> options, ITenantContext? tenant = null)
        : base(options)
    {
        _tenant = tenant;
    }

    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Triage> Triages => Set<Triage>();
    public DbSet<Consultation> Consultations => Set<Consultation>();
    public DbSet<DentalConsultation> DentalConsultations => Set<DentalConsultation>();
    public DbSet<Laboratory> Laboratories => Set<Laboratory>();
    public DbSet<PharmacyPrescription> PharmacyPrescriptions => Set<PharmacyPrescription>();
    public DbSet<Ancillary> Ancillaries => Set<Ancillary>();
    public DbSet<Optometrist> Optometrists => Set<Optometrist>();
    public DbSet<Ophthalmologist> Ophthalmologists => Set<Ophthalmologist>();
    public DbSet<ServiceRecord> ServiceRecords => Set<ServiceRecord>();
    public DbSet<ProgramDrug> ProgramDrugs => Set<ProgramDrug>();
    public DbSet<FeedbackLink> FeedbackLinks => Set<FeedbackLink>();
    public DbSet<FeedbackResponse> FeedbackResponses => Set<FeedbackResponse>();
    public DbSet<FeedbackInvite> FeedbackInvites => Set<FeedbackInvite>();
    public DbSet<Referral> Referrals => Set<Referral>();
    public DbSet<ReferralNotificationRead> ReferralNotificationReads => Set<ReferralNotificationRead>();
    public DbSet<ClientNumberSequence> ClientNumberSequences => Set<ClientNumberSequence>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantLogo> TenantLogos => Set<TenantLogo>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AppRole> Roles => Set<AppRole>();
    public DbSet<RoleModuleAccess> RoleModuleAccess => Set<RoleModuleAccess>();
    public DbSet<UserModuleAccess> UserModuleAccess => Set<UserModuleAccess>();
    public DbSet<HospitalSettings> HospitalSettings => Set<HospitalSettings>();
    public DbSet<HospitalModuleConfig> HospitalModuleConfigs => Set<HospitalModuleConfig>();
    public DbSet<ModuleReferralLink> ModuleReferralLinks => Set<ModuleReferralLink>();
    public DbSet<CareProgram> CarePrograms => Set<CareProgram>();
    public DbSet<ProgramPatientId> ProgramPatientIds => Set<ProgramPatientId>();
    public DbSet<CareProgramStaff> CareProgramStaff => Set<CareProgramStaff>();
    public DbSet<SecondaryOutreachRegistration> SecondaryOutreachRegistrations => Set<SecondaryOutreachRegistration>();
    public DbSet<FieldSyncReceipt> FieldSyncReceipts => Set<FieldSyncReceipt>();
    public DbSet<FieldDevice> FieldDevices => Set<FieldDevice>();
    public DbSet<FieldForwardOutbox> FieldForwardOutboxes => Set<FieldForwardOutbox>();
    public DbSet<CloudConnection> CloudConnections => Set<CloudConnection>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutreachStockItem>(e =>
        {
            e.ToTable("outreach_stock_item");
            e.HasKey(x => x.Id);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Unit).HasMaxLength(40);
            e.Property(x => x.KitName).HasMaxLength(200);
            e.HasIndex(x => new { x.CareProgramId, x.Name }).IsUnique().HasFilter("[Archived] = 0");
            e.HasOne(x => x.CareProgram).WithMany().HasForeignKey(x => x.CareProgramId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OutreachStockMovement>(e =>
        {
            e.ToTable("outreach_stock_movement");
            e.HasKey(x => x.Id);
            e.Property(x => x.Reason).HasMaxLength(40);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.HasIndex(x => x.SourceRecordId);
            e.HasOne(x => x.StockItem).WithMany().HasForeignKey(x => x.StockItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OutreachStockDay>(e =>
        {
            e.ToTable("outreach_stock_day");
            e.HasKey(x => new { x.StockItemId, x.Date });
            e.Property(x => x.Date).HasColumnType("date");
            e.HasOne(x => x.StockItem).WithMany(x => x.Days).HasForeignKey(x => x.StockItemId).OnDelete(DeleteBehavior.Cascade);
        });

        var listConverter = new StringListConverter();
        var listComparer = new ValueComparer<List<string>>(
            (a, b) => (a == null && b == null) || (a != null && b != null && a.SequenceEqual(b)),
            c => c == null ? 0 : c.Aggregate(0, (hash, item) => HashCode.Combine(hash, item == null ? 0 : item.GetHashCode())),
            c => c == null ? new List<string>() : c.ToList());

        void ConfigureList(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<List<string>> property)
        {
            property.HasConversion(listConverter);
            property.Metadata.SetValueComparer(listComparer);
            property.HasColumnType("nvarchar(max)");
        }

        modelBuilder.Entity<Tenant>(e =>
        {
            e.ToTable("tenant");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(150).IsRequired();
            e.Property(x => x.Code).HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.FacilityName).HasMaxLength(150);
            e.Property(x => x.CreatedBy).HasMaxLength(150);
            e.HasData(new Tenant
            {
                Id = Tenant.DefaultTenantId,
                Name = "MedReach",
                Code = Tenant.DefaultTenantCode,
                FacilityName = "MedReach",
                IsActive = true,
                CreatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                CreatedBy = "seed"
            });
        });

        modelBuilder.Entity<TenantLogo>(e =>
        {
            e.ToTable("tenant_logo");
            e.HasKey(x => x.TenantId);
            e.Property(x => x.ContentType).HasMaxLength(40).IsRequired();
            e.Property(x => x.UpdatedBy).HasMaxLength(150);
            e.HasOne(x => x.Tenant).WithOne().HasForeignKey<TenantLogo>(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Patient>(e =>
        {
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.ToTable("patient");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.RegisteredByName);
            e.Property(x => x.ClientNumber).HasMaxLength(50).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.ClientNumber }).IsUnique();
            e.Property(x => x.FullName).HasMaxLength(150).IsRequired();
            e.Property(x => x.AgeUnit).HasMaxLength(20);
            e.Property(x => x.Sex).HasMaxLength(20);
            e.Property(x => x.PhoneNumber).HasMaxLength(50);
            e.Property(x => x.MonthlyIncome).HasPrecision(14, 0);
            e.HasOne(x => x.CareProgram)
                .WithMany()
                .HasForeignKey(x => x.CareProgramId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.TenantId);
        });

        modelBuilder.Entity<CareProgram>(e =>
        {
            ConfigureList(e.Property(x => x.ServicePoints));
            e.ToTable("care_program");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.TargetAudience).HasMaxLength(300);
            e.Property(x => x.TargetAgeGroup).HasMaxLength(100);
            e.Property(x => x.TargetCommunity).HasMaxLength(300);
            e.Property(x => x.TargetedTreatment).HasMaxLength(300);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ProgramType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.LinkedClinicalModule).HasConversion<string>().HasMaxLength(50);
            e.Property(x => x.PatientIdMode).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.OutreachCode).HasMaxLength(12).IsRequired();
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.TenantId);
        });

        modelBuilder.Entity<ProgramPatientId>(e =>
        {
            e.ToTable("program_patient_id");
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(50).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.CareProgramId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CareProgramId, x.Status });
            e.HasOne(x => x.CareProgram)
                .WithMany(p => p.PatientIds)
                .HasForeignKey(x => x.CareProgramId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CareProgramStaff>(e =>
        {
            e.ToTable("care_program_staff");
            e.HasKey(x => new { x.CareProgramId, x.UserId });
            e.HasOne(x => x.CareProgram)
                .WithMany()
                .HasForeignKey(x => x.CareProgramId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SecondaryOutreachRegistration>(e =>
        {
            e.ToTable("secondary_outreach_registration");
            e.HasKey(x => x.Id);
            e.Property(x => x.FullName).HasMaxLength(150).IsRequired();
            e.Property(x => x.Sex).HasMaxLength(20).IsRequired();
            e.Property(x => x.Status).HasMaxLength(50).IsRequired();
            e.Property(x => x.RegistrationCode).HasMaxLength(50);
            e.HasIndex(x => x.CareProgramId);
            // The database refuses a repeated number even if the application ever tried to save one.
            e.HasIndex(x => new { x.CareProgramId, x.RegistrationCode }).IsUnique().HasFilter("[RegistrationCode] IS NOT NULL");
            e.HasOne(x => x.CareProgram)
                .WithMany()
                .HasForeignKey(x => x.CareProgramId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ProgramPatientId)
                .WithMany()
                .HasForeignKey(x => x.ProgramPatientIdId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<FieldSyncReceipt>(e =>
        {
            e.ToTable("field_sync_receipt");
            e.HasKey(x => x.ClientRecordId);
            e.Property(x => x.DeviceId).HasMaxLength(80).IsRequired();
            e.Property(x => x.RecordType).HasMaxLength(40).IsRequired();
            e.Property(x => x.ClientNumber).HasMaxLength(50);
            e.HasIndex(x => new { x.DeviceId, x.RecordType });
        });

        modelBuilder.Entity<FieldDevice>(e =>
        {
            e.ToTable("field_device");
            e.HasKey(x => new { x.TenantId, x.DeviceId });
            e.Property(x => x.DeviceId).HasMaxLength(80);
            e.Property(x => x.DeviceLabel).HasMaxLength(120);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.LastActor).HasMaxLength(120);
            e.Property(x => x.AuthorizedBy).HasMaxLength(120);
            e.Property(x => x.BlockedBy).HasMaxLength(120);
            e.Property(x => x.ComputerKeyHash).HasMaxLength(64);
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<CloudConnection>(e =>
        {
            e.ToTable("cloud_connection");
            e.HasKey(x => x.TenantId);
            e.Property(x => x.ComputerId).HasMaxLength(80).IsRequired();
            e.Property(x => x.Label).HasMaxLength(120).IsRequired();
            e.Property(x => x.CloudAddress).HasMaxLength(300).IsRequired();
            e.Property(x => x.ProtectedKey).HasMaxLength(2000).IsRequired();
            e.Property(x => x.ConnectedBy).HasMaxLength(120).IsRequired();
            e.Property(x => x.Refused).HasMaxLength(500);
        });

        modelBuilder.Entity<FieldForwardOutbox>(e =>
        {
            e.ToTable("field_forward_outbox");
            e.HasKey(x => x.ClientRecordId);
            e.Property(x => x.RecordType).HasMaxLength(40).IsRequired();
            e.Property(x => x.DeviceId).HasMaxLength(80).IsRequired();
            e.Property(x => x.DeviceLabel).HasMaxLength(120);
            e.Property(x => x.PayloadJson).IsRequired();
            e.Property(x => x.ClientNumber).HasMaxLength(50);
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => new { x.Status, x.QueuedAtUtc });
        });

        modelBuilder.Entity<Triage>(e =>
        {
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.ToTable("ren_triage");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Consultation>(e =>
        {
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.ToTable("consultation");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
            // Prescriptions are saved on their own by ConsultationService.
            e.Ignore(x => x.Prescriptions);
            ConfigureList(e.Property(x => x.Diagnoses));
            ConfigureList(e.Property(x => x.Treatments));
            ConfigureList(e.Property(x => x.ServicesReferred));
            ConfigureList(e.Property(x => x.OthersDiagnosis));
            ConfigureList(e.Property(x => x.OthersTreatment));
        });

        modelBuilder.Entity<DentalConsultation>(e =>
        {
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.ToTable("dental_consultation");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
            ConfigureList(e.Property(x => x.Diagnoses));
            ConfigureList(e.Property(x => x.Treatments));
            ConfigureList(e.Property(x => x.DispensedItems));
            ConfigureList(e.Property(x => x.ServicesReferred));
            ConfigureList(e.Property(x => x.OthersDiagnosis));
            ConfigureList(e.Property(x => x.OthersTreatment));
        });

        modelBuilder.Entity<Laboratory>(e =>
        {
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.ToTable("ren_laboratory");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PharmacyPrescription>(e =>
        {
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.ToTable("ren_pharmacy_prescription");
            e.HasKey(x => x.Id);
            e.Property(x => x.DispensedBy).HasMaxLength(150);
            e.Property(x => x.SubstituteDrug).HasMaxLength(200);
            e.Property(x => x.SubstituteDose).HasMaxLength(320);
            e.Property(x => x.SubstituteReason).HasMaxLength(200);
            e.HasIndex(x => x.ConsultationId);
            e.HasIndex(x => x.AncillaryId);
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasSentinel((DispensationStatus)(-1))
                .HasDefaultValue(DispensationStatus.PENDING);
        });

        modelBuilder.Entity<Ancillary>(e =>
        {
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.ToTable("ancillary_service");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
            ConfigureList(e.Property(x => x.Services));
        });

        modelBuilder.Entity<Optometrist>(e =>
        {
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.ToTable("ren_optometrist");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
            ConfigureList(e.Property(x => x.Diagnoses));
            ConfigureList(e.Property(x => x.Treatments));
            ConfigureList(e.Property(x => x.Services));
            ConfigureList(e.Property(x => x.Medications));
            e.Property(x => x.TonometryRight).HasPrecision(5, 1);
            e.Property(x => x.TonometryLeft).HasPrecision(5, 1);
            e.Property(x => x.RecommendedSurgery).HasMaxLength(200);
            e.Property(x => x.SurgeryRefusalReason).HasMaxLength(200);
        });

        modelBuilder.Entity<ServiceRecord>(e =>
        {
            e.ToTable("service_record");
            e.HasKey(x => x.Id);
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.Property(x => x.Module).HasConversion<string>().HasMaxLength(50);
            ConfigureAnswers(e.Property(x => x.Answers));
            e.HasIndex(x => new { x.PatientId, x.Module });
            e.HasOne(x => x.Patient).WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FeedbackLink>(e =>
        {
            e.ToTable("feedback_link");
            e.HasKey(x => x.CareProgramId);
            e.Property(x => x.Token).HasMaxLength(20).IsRequired();
            e.Property(x => x.UpdatedBy).HasMaxLength(255);
            e.HasIndex(x => x.Token).IsUnique();
            e.HasOne(x => x.CareProgram).WithMany().HasForeignKey(x => x.CareProgramId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FeedbackResponse>(e =>
        {
            e.ToTable("feedback_response");
            e.HasKey(x => x.Id);
            e.Property(x => x.PatientNumber).HasMaxLength(50);
            ConfigureAnswers(e.Property(x => x.Answers));
            e.HasIndex(x => new { x.CareProgramId, x.PatientNumber });
            e.HasOne(x => x.CareProgram).WithMany().HasForeignKey(x => x.CareProgramId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FeedbackInvite>(e =>
        {
            e.ToTable("feedback_invite");
            e.HasKey(x => new { x.CareProgramId, x.PatientId });
            e.Property(x => x.SentBy).HasMaxLength(255);
            e.HasOne(x => x.CareProgram).WithMany().HasForeignKey(x => x.CareProgramId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProgramDrug>(e =>
        {
            e.ToTable("program_drug");
            e.HasKey(x => x.Id);
            e.Property(x => x.Category).HasMaxLength(100).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Dosage).HasMaxLength(100);
            e.Property(x => x.Frequency).HasMaxLength(100);
            e.Property(x => x.Duration).HasMaxLength(100);
            ConfigureList(e.Property(x => x.PreviousNames));
            e.HasIndex(x => new { x.CareProgramId, x.Name }).IsUnique();
            e.HasOne(x => x.CareProgram).WithMany().HasForeignKey(x => x.CareProgramId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Ophthalmologist>(e =>
        {
            e.Property(x => x.UpdatedDate).IsConcurrencyToken();
            e.ToTable("ren_ophthalmologist");
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
            ConfigureList(e.Property(x => x.Diagnoses));
            ConfigureList(e.Property(x => x.Treatments));
            ConfigureList(e.Property(x => x.Surgeries));
            ConfigureList(e.Property(x => x.OthersDiagnosis));
            ConfigureList(e.Property(x => x.OthersTreatment));
            ConfigureList(e.Property(x => x.OtherSurgery));
        });

        modelBuilder.Entity<Referral>(e =>
        {
            e.ToTable("ren_referral");
            e.HasKey(x => x.Id);
            e.Property(x => x.SourceModule).HasConversion<string>().HasMaxLength(50);
            e.Property(x => x.TargetModule).HasConversion<string>().HasMaxLength(50);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.AttendedBy).HasMaxLength(150);
            e.Property(x => x.CompletedBy).HasMaxLength(150);
            e.Property(x => x.CancelledReason).HasMaxLength(500);
            e.HasIndex(x => new { x.TargetModule, x.Status, x.Priority, x.CreatedDate });
            e.HasOne(x => x.Patient)
                .WithMany()
                .HasForeignKey(x => x.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ReferralNotificationRead>(e =>
        {
            e.ToTable("referral_notification_read");
            e.HasKey(x => new { x.UserId, x.ReferralId });
            e.Property(x => x.ReadAt).IsRequired();
        });

        modelBuilder.Entity<ClientNumberSequence>(e =>
        {
            e.ToTable("client_number_sequence");
            e.HasKey(x => x.Id);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasData(new ClientNumberSequence
            {
                Id = 1,
                Version = 0,
                LastSequence = 0
            });
        });

        modelBuilder.Entity<AppRole>(e =>
        {
            e.ToTable("app_role");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique().HasFilter("[Archived] = 0");
            e.Property(x => x.Description).HasMaxLength(500);
        });

        modelBuilder.Entity<AppUser>(e =>
        {
            e.ToTable("app_user");
            e.HasKey(x => x.Id);
            e.Property(x => x.UserName).HasMaxLength(80).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.UserName }).IsUnique();
            e.Property(x => x.FullName).HasMaxLength(150).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(500).IsRequired();
            e.Property(x => x.Email).HasMaxLength(254);
            e.HasOne(x => x.Tenant)
                .WithMany(t => t.Users)
                .HasForeignKey(x => x.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Role)
                .WithMany(r => r.Users)
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.ModuleAccess)
                .WithOne(m => m.User)
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserModuleAccess>(e =>
        {
            e.ToTable("user_module_access");
            e.HasKey(x => new { x.UserId, x.Module });
            e.Property(x => x.Module).HasConversion<string>().HasMaxLength(50);
        });

        modelBuilder.Entity<RoleModuleAccess>(e =>
        {
            e.ToTable("role_module_access");
            e.HasKey(x => new { x.RoleId, x.Module });
            e.Property(x => x.Module).HasConversion<string>().HasMaxLength(50);
            e.HasOne(x => x.Role)
                .WithMany(r => r.ModuleAccess)
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HospitalSettings>(e =>
        {
            e.ToTable("hospital_settings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.FacilityName).HasMaxLength(150).IsRequired();
            e.Property(x => x.ClientNumberPrefix).HasMaxLength(10).IsRequired();
            e.Property(x => x.WebAccessUrl).HasMaxLength(500);
            e.Property(x => x.ApiAccessUrl).HasMaxLength(500);
            e.Property(x => x.TimeZoneId).HasMaxLength(100).IsRequired();
            e.Property(x => x.LanAccessPasswordHash).HasMaxLength(500);
            e.Property(x => x.UpdatedBy).HasMaxLength(150);
            e.HasIndex(x => x.TenantId).IsUnique();
            e.HasOne(x => x.Tenant)
                .WithMany()
                .HasForeignKey(x => x.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasData(new Domain.Entities.HospitalSettings
            {
                Id = 1,
                TenantId = Tenant.DefaultTenantId,
                FacilityName = "MedReach",
                ClientNumberPrefix = "ACH",
                TimeZoneId = "UTC",
                OutreachModuleEnabled = true
            });
        });

        modelBuilder.Entity<HospitalModuleConfig>(e =>
        {
            e.ToTable("hospital_module_config");
            e.HasKey(x => new { x.TenantId, x.Module });
            e.Property(x => x.Module).HasConversion<string>().HasMaxLength(50);
        });

        modelBuilder.Entity<ModuleReferralLink>(e =>
        {
            e.ToTable("module_referral_link");
            e.HasKey(x => new { x.TenantId, x.SourceModule, x.TargetModule });
            e.Property(x => x.SourceModule).HasConversion<string>().HasMaxLength(50);
            e.Property(x => x.TargetModule).HasConversion<string>().HasMaxLength(50);
        });

        ApplyTenantFilters(modelBuilder);
    }

    /// <summary>Answers to the questions of a shared form, kept as JSON.</summary>
    private static void ConfigureAnswers(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<Dictionary<string, string>> property)
        => property
            .HasConversion(
                v => System.Text.Json.JsonSerializer.Serialize(v, (System.Text.Json.JsonSerializerOptions?)null),
                v => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(v, (System.Text.Json.JsonSerializerOptions?)null) ?? new(),
                new ValueComparer<Dictionary<string, string>>(
                    (a, b) => a != null && b != null && a.Count == b.Count && !a.Except(b).Any(),
                    v => v.Aggregate(0, (hash, x) => hash ^ HashCode.Combine(x.Key, x.Value)),
                    v => new Dictionary<string, string>(v)))
            .HasColumnType("nvarchar(max)");
}
