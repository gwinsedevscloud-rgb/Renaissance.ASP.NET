using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Helpers;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IHimReportService
{
    /// <summary>One outreach, HIM or VF+, or every HIM outreach when none is given. Null outside MedReach. Days are Nigerian days; both ends are included.</summary>
    Task<HimReportDto?> GetAsync(Guid? careProgramId, DateTime? from, DateTime? to, CancellationToken cancellationToken = default);
}

/// <summary>Works out the Health-in-Motion report from the service-point records each time it is opened.</summary>
public class HimReportService(IApplicationDbContext db, ITenantContext tenant) : IHimReportService
{
    private const int TopRows = 10;

    // The age groups used on the team's KoboToolbox form.
    private static readonly string[] AgeGroups = ["Under 5", "5 – 12", "13 – 24", "25 – 59", "60 and above"];

    private static readonly (string Name, Func<string, bool> Is)[] ScreeningTests =
    [
        ("HIV", n => n.Contains("hiv")),
        ("Malaria", n => n.Contains("malaria")),
        ("Hepatitis B", n => n.Contains("hepatitis b") || n.Contains("hbsag")),
        ("Hepatitis C", n => n.Contains("hepatitis c") || n.Contains("hcv")),
        ("PSA", n => n is "psa" || n.Contains("prostate"))
    ];

    private sealed record Person(
        Guid Id, string Sex, int Age, string AgeUnit, string? MaritalStatus, DateTime? At)
    {
        public int? Years => ClinicalRanges.AgeInYears(Age, AgeUnit);

        public string Group => Years switch { < 5 => AgeGroups[0], <= 12 => AgeGroups[1], <= 24 => AgeGroups[2], <= 59 => AgeGroups[3], _ => AgeGroups[4] };

        public bool Is(string sex) => string.Equals(Sex, sex, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<HimReportDto?> GetAsync(Guid? careProgramId, DateTime? from, DateTime? to, CancellationToken cancellationToken = default)
    {
        if (tenant.TenantId != Tenant.DefaultTenantId)
        {
            return null;
        }

        var programs = await db.CarePrograms.AsNoTracking()
            .Where(p => p.ProgramType == CareProgramType.Primary || p.ProgramType == CareProgramType.VisionFirstPlus)
            .OrderByDescending(p => p.StartDate)
            .ToListAsync(cancellationToken);
        var ids = programs.Where(p => careProgramId is null ? p.ProgramType == CareProgramType.Primary : p.Id == careProgramId).Select(p => p.Id).ToList();
        var isVisionFirst = programs.Any(p => p.Id == careProgramId && p.ProgramType == CareProgramType.VisionFirstPlus);
        var start = from is { } first ? NigeriaTime.StartOfDayUtc(first) : DateTime.MinValue;
        var end = to is { } last ? NigeriaTime.StartOfDayUtc(last.Date.AddDays(1)) : DateTime.MaxValue;

        var people = await db.Patients.AsNoTracking()
            .Where(p => !p.Archived && p.CareProgramId != null && ids.Contains(p.CareProgramId.Value))
            .Select(p => new Person(p.Id, p.Sex, p.Age, p.AgeUnit, p.MaritalStatus, p.CreatedDate))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        // Medicine counts on the day it was given, everything else on the day it was recorded. Oldest first.
        var triage = await db.Triages.AsNoTracking()
            .Where(x => !x.Archived && x.CreatedDate >= start && x.CreatedDate < end && !x.Patient!.Archived && x.Patient.CareProgramId != null && ids.Contains(x.Patient.CareProgramId.Value))
            .OrderBy(x => x.CreatedDate)
            .Select(x => new { x.PatientId, x.SystolicBp, x.DiastolicBp, x.Weight, x.Height }).ToListAsync(cancellationToken);
        var lab = await db.Laboratories.AsNoTracking()
            .Where(x => !x.Archived && x.CreatedDate >= start && x.CreatedDate < end && !x.Patient!.Archived && x.Patient.CareProgramId != null && ids.Contains(x.Patient.CareProgramId.Value))
            .OrderBy(x => x.CreatedDate)
            .Select(x => new { x.PatientId, x.TestName, x.Result }).ToListAsync(cancellationToken);
        var consultations = await db.Consultations.AsNoTracking()
            .Where(x => !x.Archived && x.CreatedDate >= start && x.CreatedDate < end && !x.Patient!.Archived && x.Patient.CareProgramId != null && ids.Contains(x.Patient.CareProgramId.Value))
            .Select(x => new { x.PatientId, x.Diagnoses, x.OthersDiagnosis, x.Referred, x.ServicesReferred }).ToListAsync(cancellationToken);
        var dental = await db.DentalConsultations.AsNoTracking()
            .Where(x => !x.Archived && x.CreatedDate >= start && x.CreatedDate < end && !x.Patient!.Archived && x.Patient.CareProgramId != null && ids.Contains(x.Patient.CareProgramId.Value))
            .Select(x => new { x.PatientId, x.Diagnoses, x.OthersDiagnosis, x.Referred, x.ServicesReferred }).ToListAsync(cancellationToken);
        var eye = await db.Optometrists.AsNoTracking()
            .Where(x => !x.Archived && x.CreatedDate >= start && x.CreatedDate < end && !x.Patient!.Archived && x.Patient.CareProgramId != null && ids.Contains(x.Patient.CareProgramId.Value))
            .Select(x => new { x.PatientId, x.Diagnoses, x.Treatments, x.GlassesDispensed, x.Referred }).ToListAsync(cancellationToken);
        var ancillary = await db.Ancillaries.AsNoTracking()
            .Where(x => !x.Archived && x.CreatedDate >= start && x.CreatedDate < end && !x.Patient!.Archived && x.Patient.CareProgramId != null && ids.Contains(x.Patient.CareProgramId.Value))
            .Select(x => new { x.PatientId, x.CondomsDispensed, x.DewormingGiven, x.NetDispensed }).ToListAsync(cancellationToken);
        var medicines = await db.PharmacyPrescriptions.AsNoTracking()
            .Where(x => !x.Archived && (x.DispensedDate ?? x.CreatedDate) >= start && (x.DispensedDate ?? x.CreatedDate) < end
                        && !x.Patient!.Archived && x.Patient.CareProgramId != null && ids.Contains(x.Patient.CareProgramId.Value))
            .Select(x => new { x.PatientId, x.Status, x.DrugCategory, x.DrugName, x.Substituted, x.SubstituteDrug, x.QuantityDispensed, x.AncillaryId })
            .ToListAsync(cancellationToken);
        var others = await db.ServiceRecords.AsNoTracking()
            .Where(x => !x.Archived && x.CreatedDate >= start && x.CreatedDate < end && !x.Patient!.Archived && x.Patient.CareProgramId != null && ids.Contains(x.Patient.CareProgramId.Value))
            .OrderBy(x => x.CreatedDate)
            .Select(x => new { x.PatientId, x.Module, x.Answers }).ToListAsync(cancellationToken);

        var registered = people.Values.Where(p => p.At >= start && p.At < end).ToList();
        var given = medicines.Where(m => m.Status == DispensationStatus.DISPENSED).ToList();
        string? Given(string? name, bool substituted, string? instead) => substituted ? instead : name;

        // A net handed out at Ancillary is that service point's work, not the pharmacy's.
        var services = new List<(string Name, List<Guid> Patients)>
        {
            ("Nursing Triage", triage.Select(x => x.PatientId).ToList()),
            ("Laboratory", lab.Select(x => x.PatientId).ToList()),
            ("General Consultation", consultations.Select(x => x.PatientId).ToList()),
            ("Dental Care", dental.Select(x => x.PatientId).ToList()),
            ("Eyecare", eye.Select(x => x.PatientId).ToList()),
            ("ECG Screening", others.Where(x => x.Module == AppModule.Ecg).Select(x => x.PatientId).ToList()),
            ("Pharmacy", given.Where(x => x.AncillaryId == null).Select(x => x.PatientId).ToList())
        };
        if (isVisionFirst || ancillary.Count > 0)
        {
            services.Add(("Ancillary", ancillary.Select(x => x.PatientId).ToList()));
        }

        if (isVisionFirst)
        {
            services.Add(("Cancer Care", others.Where(x => x.Module == AppModule.CancerCare).Select(x => x.PatientId).ToList()));
            services.Add(("Post Eye Surgery", others.Where(x => x.Module == AppModule.PostEyeSurgery).Select(x => x.PatientId).ToList()));
        }

        var attended = services.SelectMany(s => s.Patients).ToHashSet();
        var reached = registered.Select(p => p.Id).Union(attended).Where(people.ContainsKey).ToHashSet();

        static bool Refers(bool? referred, List<string>? to) => referred == true || to is { Count: > 0 };
        var referredPeople = consultations.Where(x => Refers(x.Referred, x.ServicesReferred)).Select(x => x.PatientId)
            .Concat(dental.Where(x => Refers(x.Referred, x.ServicesReferred)).Select(x => x.PatientId))
            .Concat(eye.Where(x => x.Referred == true).Select(x => x.PatientId))
            .Concat(others.Where(x => x.Answers.GetValueOrDefault("referred") == ServiceForms.Yes).Select(x => x.PatientId))
            .ToHashSet();

        // Each person counts once, with the latest reading that could be placed in a range.
        var bloodPressure = triage
            .Select(x => (x.PatientId, ClinicalRanges.ClassifyBloodPressure(x.SystolicBp, x.DiastolicBp)?.Label));
        var bodyMass = triage
            .Select(x => (x.PatientId, ClinicalRanges.ClassifyBmi(ClinicalRanges.Bmi(x.Weight, x.Height), people.GetValueOrDefault(x.PatientId)?.Years)?.Label));
        IEnumerable<(Guid, string?)> LabRange(Func<string?, bool> test) => lab.Where(x => test(x.TestName))
            .Select(x => (x.PatientId, ClinicalRanges.ReadLabResult(x.TestName, x.Result)?.Category?.Label));

        var dewormed = ancillary.Where(x => x.DewormingGiven == true).Select(x => x.PatientId)
            .Concat(given.Where(x => ServiceForms.IsDewormer(Given(x.DrugName, x.Substituted, x.SubstituteDrug))).Select(x => x.PatientId))
            .ToHashSet();
        var nets = ancillary.Where(x => x.NetDispensed == true).Select(x => x.PatientId)
            .Concat(given.Where(x => x.DrugCategory == Medicines.Net).Select(x => x.PatientId))
            .ToHashSet();

        return new HimReportDto
        {
            GeneratedAt = DateTime.UtcNow,
            Outreaches = programs.Where(p => !p.Archived).Select(p => new ReportOutreachDto
            {
                Id = p.Id, Name = p.Name, ProgramType = p.ProgramType, Status = p.Status,
                Location = p.TargetCommunity, StartDate = p.StartDate, EndDate = p.EndDate
            }).ToList(),
            PeopleReached = reached.Count,
            Registered = registered.Count,
            Attended = attended.Count,
            ServiceRecords = services.Sum(s => s.Patients.Count),
            Referred = referredPeople.Count,
            RegistrationsByDay = registered
                .GroupBy(p => DateOnly.FromDateTime(NigeriaTime.From(p.At!.Value)))
                .OrderBy(g => g.Key)
                .Select(g => new DailyCountDto { Date = g.Key, Count = g.Count() })
                .ToList(),
            Registration =
            [
                Answers("Gender", registered, p => p.Sex),
                Answers("Marital status", registered, p => p.MaritalStatus)
            ],
            AgeAndSex = ByAge(group =>
            {
                var inGroup = registered.Where(p => p.Group == group).ToList();
                return (inGroup.Count(p => p.Is("Male")), inGroup.Count(p => p.Is("Female")), inGroup.Count);
            }),
            Services = services.Select(s =>
            {
                var patients = s.Patients.Distinct().ToList();
                return new ReportServiceDto
                {
                    Name = s.Name,
                    Records = s.Patients.Count,
                    Patients = patients.Count,
                    Male = patients.Count(p => people.GetValueOrDefault(p)?.Is("Male") == true),
                    Female = patients.Count(p => people.GetValueOrDefault(p)?.Is("Female") == true),
                    Percent = Percent(patients.Count, reached.Count)
                };
            }).ToList(),
            Indicators =
            [
                Latest("Blood pressure", bloodPressure, ["Low", "Normal", "High", "High and low"]),
                Latest("BMI range (adults)", bodyMass, ["Underweight", "Normal", "Overweight", "Obese", "Morbidly obese"]),
                Latest("Random blood sugar", LabRange(ClinicalRanges.IsRandomBloodSugar), ["Low", "Normal", "Pre-diabetic", "Diabetic"]),
                Latest("Cholesterol", LabRange(ClinicalRanges.IsCholesterol), ["Low", "Normal", "Borderline", "High"]),
                Latest("ECG result", others.Where(x => x.Module == AppModule.Ecg).Select(x => (x.PatientId, x.Answers.GetValueOrDefault("result"))),
                    ["Normal", "Abnormal", "Could not be read"])
            ],
            Tests = ScreeningTests.Select(test =>
            {
                var results = lab.Where(x => x.TestName is { } name && test.Is(name.Trim().ToLowerInvariant()) && !string.IsNullOrWhiteSpace(x.Result))
                    .GroupBy(x => x.PatientId)
                    .Select(g => g.Any(x => LaboratorySurveillanceHelper.IsPositiveResult(x.TestName, x.Result)) ? 1
                        : g.Any(x => LaboratorySurveillanceHelper.IsNegativeResult(x.Result)) ? -1 : 0)
                    .ToList();
                var positive = results.Count(r => r > 0);
                return new ReportTestDto
                {
                    Name = test.Name, Tested = results.Count, Positive = positive, Negative = results.Count(r => r < 0),
                    Unclear = results.Count(r => r == 0), PositivePercent = Percent(positive, results.Count)
                };
            }).ToList(),
            Prevention = ByAge(group =>
            {
                bool In(Guid id) => people.GetValueOrDefault(id)?.Group == group;
                return (dewormed.Count(In), nets.Count(In), dewormed.Union(nets).Count(In));
            }),
            CondomsGiven = ancillary.Sum(x => x.CondomsDispensed ?? 0)
                + given.Where(x => ServiceForms.IsCondom(Given(x.DrugName, x.Substituted, x.SubstituteDrug))).Sum(x => x.QuantityDispensed ?? 1),
            Pharmacy = new ReportPharmacyDto
            {
                Prescribed = medicines.Count,
                Given = given.Count,
                Substituted = given.Count(x => x.Substituted),
                NotGiven = medicines.Count(x => x.Status == DispensationStatus.DECLINED),
                Waiting = medicines.Count(x => x.Status == DispensationStatus.PENDING)
            },
            Conditions =
            [
                Top("General diagnoses", consultations.Select(x => (x.PatientId, x.Diagnoses.Concat(x.OthersDiagnosis)))),
                Top("Eye diagnoses", eye.Select(x => (x.PatientId, x.Diagnoses.AsEnumerable()))),
                Top("Eye treatment", eye.Select(x => (x.PatientId, x.GlassesDispensed == true ? x.Treatments.Append("Glasses given") : x.Treatments))),
                Top("Dental diagnoses", dental.Select(x => (x.PatientId, x.Diagnoses.Concat(x.OthersDiagnosis)))),
                Top("Medicines given", given.Select(x => (x.PatientId, (IEnumerable<string>)[Given(x.DrugName, x.Substituted, x.SubstituteDrug) ?? ""])))
            ]
        };
    }

    private static double Percent(int part, int whole) => whole == 0 ? 0 : Math.Round(100.0 * part / whole, 1);

    private static List<ReportAgeRowDto> ByAge(Func<string, (int First, int Second, int Total)> count)
        => AgeGroups.Select(group =>
        {
            var (first, second, total) = count(group);
            return new ReportAgeRowDto { AgeGroup = group, First = first, Second = second, Total = total };
        }).ToList();

    private static ReportBreakdownDto Answers(string title, List<Person> people, Func<Person, string?> answer)
        => new()
        {
            Title = title,
            People = people.Count,
            Rows = people
                .GroupBy(p => Tidy(answer(p)) ?? "Not recorded", StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key == "Not recorded")
                .ThenByDescending(g => g.Count())
                .Select(g => new LabelCountDto { Label = g.Key, Count = g.Count(), Percent = Percent(g.Count(), people.Count) })
                .ToList()
        };

    /// <summary>Every range is listed, in order, even when nobody falls in it.</summary>
    private static ReportBreakdownDto Latest(string title, IEnumerable<(Guid PatientId, string? Label)> readings, string[] ranges)
    {
        // A reading in a gap of the agreed ranges has an empty label.
        var latest = readings.Where(r => r.Label is not null)
            .GroupBy(r => r.PatientId)
            .Select(g => g.Last().Label is { Length: > 0 } label ? label : "Check by hand")
            .ToList();
        return new ReportBreakdownDto
        {
            Title = title,
            People = latest.Count,
            Rows = ranges.Where(r => r != "High and low").Concat(latest.Distinct().Where(l => l is "Check by hand" or "High and low"))
                .Select(r => new LabelCountDto { Label = r, Count = latest.Count(l => l == r), Percent = Percent(latest.Count(l => l == r), latest.Count) })
                .ToList()
        };
    }

    /// <summary>The most common answers. A person counts once for each, however often it was recorded.</summary>
    private static ReportBreakdownDto Top(string title, IEnumerable<(Guid PatientId, IEnumerable<string> Values)> records)
    {
        var pairs = records
            .SelectMany(r => r.Values.Select(v => (r.PatientId, Label: Tidy(v))))
            .Where(p => p.Label is not null)
            .ToList();
        var people = pairs.Select(p => p.PatientId).Distinct().Count();
        var groups = pairs
            .GroupBy(p => p.Label!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Label: g.Key, Count: g.Select(p => p.PatientId).Distinct().Count()))
            .OrderByDescending(g => g.Count).ThenBy(g => g.Label)
            .ToList();
        return new ReportBreakdownDto
        {
            Title = title,
            People = people,
            Note = groups.Count > TopRows ? $"The {TopRows} most common of {groups.Count}." : string.Empty,
            Rows = groups.Take(TopRows).Select(g => new LabelCountDto { Label = g.Label, Count = g.Count, Percent = Percent(g.Count, people) }).ToList()
        };
    }

    private static string? Tidy(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
