using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Infrastructure.Persistence;

/// <summary>
/// Once, on the online server only (SampleData:NewPatients): takes MedReach's old patients out of the app and puts in
/// made-up ones that follow the present HIM and VF+ steps. Old records are archived, not erased, and carry
/// <see cref="Marker"/> in UpdatedBy so that they can be brought back. Other organizations are not touched.
/// </summary>
public class NewSamplePatients(
    RenaissanceDbContext db, IBackupService backups, IClientNumberGenerator numbers, ILogger<NewSamplePatients> logger)
{
    public const string Marker = "sample-2026-12";

    /// <summary>Only patients registered before this are old, whatever happens to the marker later.</summary>
    private static readonly DateTime Before = new(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc);

    private static readonly Dictionary<string, ListedDrug> Drugs =
        StandardDrugs.All.GroupBy(d => d.Name).ToDictionary(g => g.Key, g => g.First());

    private readonly DateTime _now = DateTime.UtcNow;

    public async Task RunOnceAsync(CancellationToken cancellationToken = default)
    {
        if (await db.Patients.IgnoreQueryFilters().AnyAsync(p => p.CreatedBy == Marker || p.UpdatedBy == Marker, cancellationToken))
        {
            return;
        }

        try
        {
            var backup = await backups.CreateAsync(Marker, cancellationToken);
            var (old, added) = await numbers.WithNumberLockAsync(async ct =>
            {
                var archived = await ArchiveOldAsync(ct);
                var count = await AddAsync(CareProgramType.Primary, "Health-in-Motion", "HIM", Him, ct)
                            + await AddAsync(CareProgramType.VisionFirstPlus, "Vision First Plus", "VFP", VisionFirst, ct);
                await db.SaveChangesAsync(ct);
                return (archived, count);
            }, cancellationToken);
            logger.LogWarning("Archived {Old} old MedReach patients and added {Added} sample patients. Backup: {Backup}.",
                old, added, backup.Backup.FileName);
        }
        catch (Exception ex)
        {
            // Nothing was changed. The site must still start.
            db.ChangeTracker.Clear();
            logger.LogError(ex, "The sample patients were not replaced.");
        }
        finally
        {
            // The backup switches it on for whole-database reading.
            db.TenantIsolationDisabled = false;
        }
    }

    private async Task<int> ArchiveOldAsync(CancellationToken cancellationToken)
    {
        var old = db.Patients.Where(p => p.TenantId == Tenant.DefaultTenantId && p.CreatedDate < Before);
        var ids = old.Select(p => p.Id);

        async Task Archive<T>(IQueryable<T> records) where T : AuditEntity
        {
            foreach (var record in await records.Where(r => !r.Archived).ToListAsync(cancellationToken))
            {
                AuditHelper.SoftDelete(record, Marker);
            }
        }

        await Archive(db.Triages.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.Consultations.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.DentalConsultations.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.Laboratories.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.PharmacyPrescriptions.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.Ancillaries.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.Optometrists.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.Ophthalmologists.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.ServiceRecords.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.Referrals.Where(r => ids.Contains(r.PatientId)));
        await Archive(db.SecondaryOutreachRegistrations
            .Where(r => r.CareProgram!.TenantId == Tenant.DefaultTenantId && r.CreatedDate < Before));

        var patients = await old.Where(p => !p.Archived).ToListAsync(cancellationToken);
        patients.ForEach(p => AuditHelper.SoftDelete(p, Marker));
        return patients.Count;
    }

    private async Task<int> AddAsync(
        CareProgramType type, string name, string code, Action<Func<Visit, Patient>> stories, CancellationToken cancellationToken)
    {
        // The outreach staff already work on; one is made only when none is running.
        var today = NigeriaTime.Today;
        var program = await db.CarePrograms
            .Where(p => p.TenantId == Tenant.DefaultTenantId && !p.Archived && p.ProgramType == type && p.Status == CareProgramStatus.Active)
            .OrderByDescending(p => db.CareProgramStaff.Count(s => s.CareProgramId == p.Id))
            .ThenByDescending(p => p.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (program is null)
        {
            program = new CareProgram
            {
                Id = Guid.NewGuid(), TenantId = Tenant.DefaultTenantId, Name = $"{name} (sample)", OutreachCode = $"{code}S",
                ProgramType = type, Status = CareProgramStatus.Active, StartDate = today, EndDate = today.AddDays(6), TargetCommunity = "Uyo"
            };
            AuditHelper.SetCreated(program, Marker);
            db.CarePrograms.Add(program);
            await db.SaveChangesAsync(cancellationToken);
        }

        var visits = new List<(Visit Visit, Patient Patient)>();
        stories(visit =>
        {
            var patient = new Patient
            {
                Id = Guid.NewGuid(), TenantId = Tenant.DefaultTenantId, CareProgramId = program.Id, FullName = visit.Name, Sex = visit.Sex,
                Age = visit.Age, AgeUnit = visit.Months ? PatientRules.Months : PatientRules.Years, MaritalStatus = visit.Marital,
                Occupation = visit.Work, Education = visit.School, MonthlyIncome = PatientRules.Income(visit.Income, visit.Age, visit.Months ? PatientRules.Months : PatientRules.Years)
            };
            visits.Add((visit, patient));
            return patient;
        });

        await numbers.NextForProgramAsync(program, cancellationToken);
        var serial = program.NextSerialNumber - 1;
        foreach (var (visit, patient) in visits)
        {
            while (await numbers.IsTakenAsync(numbers.FormatProgramNumber(program, serial), null, cancellationToken))
            {
                serial++;
            }

            patient.ClientNumber = numbers.FormatProgramNumber(program, serial++);
            Save(patient, visit.MinutesAgo);
        }

        program.NextSerialNumber = serial;
        return visits.Count;
    }

    private sealed record Visit(
        string Name, string Sex, int Age, int MinutesAgo, string? Marital = null, string? Work = null, string? School = null,
        decimal? Income = null, bool Months = false);

    // ----- Health-in-Motion: every step a role has to do is waiting for somebody, and some patients are finished. -----

    private void Him(Func<Visit, Patient> register)
    {
        var p = register(new("Emem Udoh", "Female", 34, 300, "Married", "Self-employed", "Secondary", 45000));
        Triage(p, 285, 118, 76, 64, 162, 38.6, 96);
        Lab(p, 260, ("Malaria Parasite_RDT", "Positive"), ("HIV Test", "Non-reactive"), ("Random Blood Sugar", "5.4 mmol/L"));
        var c = Consult(p, 235, ["Uncomplicated malaria"]);
        Medicine(p, c, 235, "Artemether/Lumefantrine (Coartem)", 6, 215, 3);
        Medicine(p, c, 235, "Paracetamol", 15, 215, 5);
        Supply(p, c, 235, Medicines.Net, Medicines.NetName, 1, 215);

        p = register(new("Okon Etim Bassey", "Male", 58, 290, "Married", "Employed", "Tertiary", 120000));
        Triage(p, 275, 164, 102, 88, 170, 36.7, 84);
        Lab(p, 250, ("Random Blood Sugar", "6.1 mmol/L"), ("Cholesterol", "6.5 mmol/L"), ("PSA", "Negative"));
        c = Consult(p, 225, ["Essential hypertension"], "Low-salt diet counselling");
        Medicine(p, c, 225, "Amlodipine", 30, 205, 30);
        Ecg(p, 190, 84, "Regular", "Normal");

        p = register(new("Blessing Akpan", "Female", 27, 280, "Single", "Unemployed", "Tertiary"));
        Triage(p, 265, 112, 70, 58, 165, 36.5, 74);
        Lab(p, 240, ("HIV Test", "Reactive"), ("Hepatitis B", "Negative"), ("Hepatitis C", "Negative"));
        c = Consult(p, 210, ["HIV infection"]);
        Medicine(p, c, 210, "TDF/3TC/DTG (TLD)", 30, 195, 30);
        Supply(p, c, 210, Medicines.Condoms, Medicines.Condoms, 20, 195);

        p = register(new("Ndifreke Essien", "Male", 45, 270, "Married", "Self-employed", "Secondary", 60000));
        Triage(p, 255, 136, 86, 95, 172, 36.8, 80);
        Lab(p, 230, ("Random Blood Sugar", "13.2 mmol/L"), ("Cholesterol", "5.0 mmol/L"));
        c = Consult(p, 205, ["Type 2 diabetes mellitus"]);
        Medicine(p, c, 205, "Metformin", 60, 185, 30);

        p = register(new("Mercy Inyang", "Female", 8, 260, "Single", null, "Primary"));
        Triage(p, 245, null, null, 24, 124, 36.6, 92);
        Dental(p, 220, ["Preventive Care"], ["DENTAL CARIES"], ["Fluoride treatments", "Oral hygiene education"], ["Toothbrush", ServiceForms.Toothpaste]);

        p = register(new("Uduak Ekanem", "Female", 63, 250, "Widowed", "Self-employed", "Primary", 20000));
        Triage(p, 235, 128, 78, 70, 158, 36.4, 76);
        Eye(p, 210, "6/24", "6/18", ["PRESBYOPIA"], ["REFRACTION"], glasses: true);

        p = register(new("Idara Sunday", "Female", 19, 240, "Single", "Unemployed", "Secondary"));
        Triage(p, 225, 88, 56, 47, 160, 37.0, 88);
        Lab(p, 200, ("Hepatitis B", "Positive"), ("Malaria Parasite_RDT", "Negative"));
        Consult(p, 180, ["Hepatitis B infection"], referredTo: "Laboratory");

        // Prescribed and waiting at the pharmacy: a net and condoms among them.
        p = register(new("Aniekan Umoh", "Male", 31, 150, "Married", "Employed", "Tertiary", 95000));
        Triage(p, 135, 122, 80, 74, 175, 36.6, 72);
        Lab(p, 110, ("HIV Test", "Non-reactive"), ("Hepatitis B", "Negative"));
        c = Consult(p, 80, ["Upper respiratory tract infection"]);
        Medicine(p, c, 80, "Amoxicillin", 21);
        Supply(p, c, 80, Medicines.Condoms, Medicines.Condoms, 12);

        p = register(new("Ekaette Asuquo", "Female", 24, 140, "Married", "Self-employed", "Secondary", 35000));
        Triage(p, 125, 110, 72, 66, 161, 37.9, 90);
        Lab(p, 100, ("Malaria Parasite_RDT", "Positive"));
        c = Consult(p, 70, ["Uncomplicated malaria"]);
        Medicine(p, c, 70, "Artemether/Lumefantrine (Coartem)", 6);
        Supply(p, c, 70, Medicines.Net, Medicines.NetName, 1);

        // Tested and waiting for the clinician.
        p = register(new("Imoh Udo", "Male", 52, 120, "Married", "Self-employed", "Primary", 40000));
        Triage(p, 105, 152, 96, 82, 168, 36.7, 86);
        Lab(p, 60, ("Random Blood Sugar", "9.4 mmol/L"), ("PSA", "Positive"));
        Waiting(p, AppModule.Laboratory, AppModule.Consultations, 60);

        // Seen at triage and sent on.
        p = register(new("Glory Effiong", "Female", 38, 95, "Divorced/Separated", "Employed", "Secondary", 55000));
        Triage(p, 80, 126, 82, 77, 159, 38.2, 94);
        Waiting(p, AppModule.Triage, AppModule.Laboratory, 80);
        p = register(new("Victor Nsikak", "Male", 14, 90, "Single", null, "Secondary"));
        Triage(p, 75, 108, 68, 50, 158, 36.5, 78);
        Waiting(p, AppModule.Triage, AppModule.Dental, 75);
        p = register(new("Comfort Ibanga", "Female", 67, 85, "Widowed", "Unemployed", "None"));
        Triage(p, 70, 172, 108, 73, 155, 36.6, 98);
        Waiting(p, AppModule.Triage, AppModule.Consultations, 70, ReferralPriority.Urgent);
        Waiting(p, AppModule.Triage, AppModule.Ecg, 70);

        // Just registered.
        foreach (var visit in new Visit[]
                 {
                     new("Samuel Edet", "Male", 41, 40, "Married", "Employed", "Tertiary", 150000),
                     new("Unwana Mfon", "Female", 30, 30, Months: true),
                     new("Nsikan Jumbo", "Female", 22, 20, "Single", "Unemployed", "Secondary")
                 })
        {
            Waiting(register(visit), AppModule.Clients, AppModule.Triage, visit.MinutesAgo);
        }
    }

    // ----- Vision First Plus -----

    private void VisionFirst(Func<Visit, Patient> register)
    {
        var p = register(new("Itoro Ukpong", "Male", 71, 295, "Married", "Unemployed", "Primary"));
        Triage(p, 280, 134, 84, 68, 166, 36.5, 78);
        var eye = Eye(p, 245, "HM", "6/60", ["MATURE CATARACT"], ["SURGERY"], pressure: (15, 16));
        (eye.RecommendedSurgery, eye.SurgeryAccepted) = ("Cataract", true);
        Form(p, AppModule.PostEyeSurgery, 120, new() { ["surgery"] = "Cataract", ["eye"] = "Right eye", ["surgeryDate"] = Day(120), ["referred"] = ServiceForms.No });

        p = register(new("Nkoyo Archibong", "Female", 59, 285, "Married", "Self-employed", "Secondary", 30000));
        Triage(p, 270, 142, 92, 79, 157, 36.7, 82);
        eye = Eye(p, 230, "6/36", "6/24", ["PTERYGIUM"], ["SURGERY"], pressure: (14, 14));
        (eye.RecommendedSurgery, eye.SurgeryAccepted, eye.SurgeryRefusalReason) = ("Pterygium", false, "Fear or anxiety");

        p = register(new("Effiong Okokon", "Male", 64, 275, "Married", "Employed", "Tertiary", 110000));
        Triage(p, 260, 138, 88, 81, 173, 36.6, 76);
        eye = Eye(p, 220, "6/18", "6/36", ["GLAUCOMA"], ["MEDICATION"], pressure: (27, 29));
        eye.Medications = ["Timolol eye drop"];

        p = register(new("Arit Bassey", "Female", 44, 265, "Married", "Self-employed", "Secondary", 50000));
        Triage(p, 250, 124, 80, 72, 163, 36.5, 74);
        Form(p, AppModule.CancerCare, 215, new()
        {
            ["parity"] = "3", ["breast"] = "Normal", ["mammogram"] = ServiceForms.No, ["cervix"] = "Squamocolumnar junction seen",
            ["acetic"] = "Negative", ["papSmear"] = ServiceForms.Yes, ["action"] = "None needed", ["referred"] = ServiceForms.No
        });
        Ancillary(p, 190, condoms: 10, dewormed: true, net: true);

        p = register(new("Ima Obong James", "Female", 51, 255, "Widowed", "Employed", "Tertiary", 80000));
        Triage(p, 240, 130, 82, 85, 160, 36.8, 80);
        Form(p, AppModule.CancerCare, 200, new()
        {
            ["parity"] = "2", ["breast"] = "Left breast lump", ["mammogram"] = ServiceForms.Yes, ["acetic"] = "Not done",
            ["action"] = "Referred for staging and treatment", ["referred"] = ServiceForms.Yes, ["referredTo"] = "Teaching hospital, Uyo"
        });

        p = register(new("Michael Akpabio", "Male", 56, 245, "Married", "Employed", "Tertiary", 200000));
        Triage(p, 230, 158, 98, 92, 171, 36.6, 104);
        Ecg(p, 195, 104, "Irregular", "Abnormal", "Atrial fibrillation");
        var c = Consult(p, 170, ["Essential hypertension"], "Low-salt diet counselling");
        Medicine(p, c, 170, "Lisinopril", 30, 150, 30);

        p = register(new("Patience Udoma", "Female", 69, 100, "Widowed", "Unemployed", "None"));
        Triage(p, 85, 126, 74, 60, 154, 36.4, 72);
        Waiting(p, AppModule.Triage, AppModule.Optometrists, 85);
        p = register(new("Ini Edem", "Female", 36, 90, "Married", "Self-employed", "Secondary", 40000));
        Triage(p, 75, 116, 74, 68, 164, 36.6, 76);
        Waiting(p, AppModule.Triage, AppModule.CancerCare, 75);

        Waiting(register(new("Edidiong Peter", "Male", 48, 35, "Married", "Employed", "Secondary", 70000)), AppModule.Clients, AppModule.Triage, 35);
        Waiting(register(new("Affiong Henshaw", "Female", 62, 25, "Widowed", "Self-employed", "Primary", 25000)), AppModule.Clients, AppModule.Triage, 25);
    }

    // ----- One record each -----

    private T Save<T>(T record, int minutesAgo) where T : AuditEntity
    {
        record.CreatedBy = record.UpdatedBy = Marker;
        record.CreatedDate = record.UpdatedDate = _now.AddMinutes(-minutesAgo);
        db.Add(record);
        return record;
    }

    private string Day(int minutesAgo) => NigeriaTime.From(_now.AddMinutes(-minutesAgo)).ToString("yyyy-MM-dd");

    private void Triage(Patient p, int ago, int? systolic, int? diastolic, double weight, double height, double temperature, int pulse)
        => Save(new Triage
        {
            Id = Guid.NewGuid(), PatientId = p.Id, SystolicBp = systolic, DiastolicBp = diastolic, Weight = weight, Height = height,
            Temperature = temperature, PulseRate = pulse, RespiratoryRate = 18, Diabetes = false, Asthma = false, SickleCell = false, Smoking = false
        }, ago);

    private void Lab(Patient p, int ago, params (string Test, string Result)[] results)
    {
        foreach (var (test, result) in results)
        {
            Save(new Laboratory { Id = Guid.NewGuid(), PatientId = p.Id, TestName = test, Result = result }, ago);
        }
    }

    private Consultation Consult(Patient p, int ago, List<string> diagnoses, string? treatment = null, string? referredTo = null)
        => Save(new Consultation
        {
            Id = Guid.NewGuid(), PatientId = p.Id, Diagnoses = diagnoses, Treatments = treatment is null ? [] : [treatment],
            Referred = referredTo is not null, ServicesReferred = referredTo is null ? [] : [referredTo]
        }, ago);

    /// <param name="givenAgo">When the pharmacy gave it; left out, it is still waiting there.</param>
    private void Medicine(Patient p, Consultation c, int ago, string name, int quantity, int? givenAgo = null, int? days = null)
    {
        var drug = Drugs[name];
        Prescribe(p, c, ago, drug.Category, name, quantity, givenAgo, days, drug.Dosage, drug.Frequency);
    }

    private void Supply(Patient p, Consultation c, int ago, string group, string name, int quantity, int? givenAgo = null)
    {
        if (group == Medicines.Net)
        {
            c.ItnOrder = true;
        }

        Prescribe(p, c, ago, group, name, quantity, givenAgo, null, null, null);
    }

    private void Prescribe(Patient p, Consultation c, int ago, string group, string name, int quantity, int? givenAgo, int? days, string? dosage, string? frequency)
        => Save(new PharmacyPrescription
        {
            Id = Guid.NewGuid(), PatientId = p.Id, ConsultationId = c.Id, DrugCategory = group, DrugName = name, Dosage = dosage, Frequency = frequency,
            QuantityPrescribed = quantity, Status = givenAgo is null ? DispensationStatus.PENDING : DispensationStatus.DISPENSED, Dispensed = givenAgo is not null,
            QuantityDispensed = givenAgo is null ? null : quantity, DaysSupplied = days, DispensedBy = givenAgo is null ? null : Marker,
            DispensedDate = givenAgo is null ? null : _now.AddMinutes(-givenAgo.Value)
        }, ago);

    private void Dental(Patient p, int ago, List<string> diagnoses, List<string> others, List<string> treatments, List<string> given)
        => Save(new DentalConsultation
        {
            Id = Guid.NewGuid(), PatientId = p.Id, Diagnoses = diagnoses, OthersDiagnosis = others, Treatments = treatments, DispensedItems = given, Referred = false
        }, ago);

    private Optometrist Eye(
        Patient p, int ago, string right, string left, List<string> diagnoses, List<string> treatments, bool glasses = false, (decimal Right, decimal Left)? pressure = null)
        => Save(new Optometrist
        {
            Id = Guid.NewGuid(), PatientId = p.Id, VisualAcuityRight = right, VisualAcuityLeft = left, Diagnoses = diagnoses, Treatments = treatments,
            Services = ["Visual Acuity testing"], GlassesDispensed = glasses, Referred = false, TonometryRight = pressure?.Right, TonometryLeft = pressure?.Left
        }, ago);

    private void Ancillary(Patient p, int ago, int condoms, bool dewormed, bool net)
        => Save(new Ancillary { Id = Guid.NewGuid(), PatientId = p.Id, CondomsDispensed = condoms, DewormingGiven = dewormed, NetDispensed = net }, ago);

    private void Ecg(Patient p, int ago, int rate, string rhythm, string result, string? finding = null)
    {
        var answers = new Dictionary<string, string> { ["rate"] = rate.ToString(), ["rhythm"] = rhythm, ["result"] = result, ["referred"] = finding is null ? ServiceForms.No : ServiceForms.Yes };
        if (finding is not null)
        {
            answers["finding"] = finding;
        }

        Form(p, AppModule.Ecg, ago, answers);
    }

    private void Form(Patient p, AppModule module, int ago, Dictionary<string, string> answers)
        => Save(new ServiceRecord { Id = Guid.NewGuid(), PatientId = p.Id, Module = module, Answers = answers }, ago);

    private void Waiting(Patient p, AppModule from, AppModule to, int ago, ReferralPriority priority = ReferralPriority.Routine)
        => Save(new Referral
        {
            Id = Guid.NewGuid(), PatientId = p.Id, SourceModule = from, TargetModule = to, Status = ReferralStatus.Pending, Priority = priority
        }, ago);
}
