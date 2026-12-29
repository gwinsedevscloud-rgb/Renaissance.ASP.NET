using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Helpers;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class StakeholdersDashboardService : IStakeholdersDashboardService
{
    private const int TrendDays = 30;
    private const int ForecastDays = 14;
    private const int ForecastBasisDays = 14;

    private readonly IApplicationDbContext _db;
    private readonly ITenantContext _tenant;

    public StakeholdersDashboardService(IApplicationDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    /// <summary>The outreaches the figures are limited to; null counts everything.</summary>
    private List<Guid>? _programIds;

    private IQueryable<Patient> Patients => _programIds is { } ids
        ? _db.Patients.Where(p => p.CareProgramId != null && ids.Contains(p.CareProgramId.Value))
        : _db.Patients;

    private IQueryable<Triage> Triages => InScope(_db.Triages);
    private IQueryable<Consultation> Consultations => InScope(_db.Consultations);
    private IQueryable<PharmacyPrescription> PharmacyPrescriptions => InScope(_db.PharmacyPrescriptions);
    private IQueryable<Laboratory> Laboratories => InScope(_db.Laboratories);
    private IQueryable<DentalConsultation> DentalConsultations => InScope(_db.DentalConsultations);
    private IQueryable<Ancillary> Ancillaries => InScope(_db.Ancillaries);
    private IQueryable<Optometrist> Optometrists => InScope(_db.Optometrists);
    private IQueryable<ServiceRecord> ServiceRecords => InScope(_db.ServiceRecords);
    private IQueryable<Ophthalmologist> Ophthalmologists => InScope(_db.Ophthalmologists);

    private IQueryable<T> InScope<T>(IQueryable<T> records) where T : AuditEntity
        => _programIds is null
            ? records
            : records.Where(e => Patients.Any(p => p.Id == EF.Property<Guid>(e, "PatientId")));

    public async Task<ConsolidatedReportDto?> GetConsolidatedAsync(
        CareProgramType? programType,
        string? location,
        CancellationToken cancellationToken = default)
    {
        if (_tenant.TenantId != Tenant.DefaultTenantId)
        {
            return null;
        }

        var programs = await _db.CarePrograms.AsNoTracking()
            .Where(p => p.ProgramType != CareProgramType.Secondary || p.LinkedClinicalModule == null)
            .Select(p => new ReportOutreach(p.Id, p.Name, p.ProgramType, p.Status, p.TargetCommunity, p.StartDate, p.EndDate, p.Archived))
            .ToListAsync(cancellationToken);

        var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var patients = await _db.Patients.AsNoTracking()
            .Where(p => !p.Archived)
            .GroupBy(p => p.CareProgramId)
            .Select(g => new { g.Key, Total = g.Count(), ThisMonth = g.Count(p => p.CreatedDate >= monthStart) })
            .ToListAsync(cancellationToken);
        var visits = await CountVisitsByProgramAsync(cancellationToken);
        var activity = await _db.SecondaryOutreachRegistrations.AsNoTracking()
            .Where(r => !r.Archived)
            .GroupBy(r => r.CareProgramId)
            .Select(g => new { g.Key, Total = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Total, cancellationToken);

        // A deleted outreach still counts while it has patients, so the locations always add up to the total.
        var seen = patients.Where(p => p.Key != null).Select(p => p.Key!.Value).Concat(activity.Keys).ToHashSet();
        programs = programs.Where(p => !p.Archived || seen.Contains(p.Id)).ToList();
        var main = programs.Where(p => p.Type != CareProgramType.Secondary).ToList();

        LocationSummaryDto Row(string? name, bool outsideOutreach, IReadOnlyCollection<ReportOutreach> group)
        {
            var him = group.Where(p => p.Type == CareProgramType.Primary).Select(p => p.Id).ToHashSet();
            var vf = group.Where(p => p.Type == CareProgramType.VisionFirstPlus).Select(p => p.Id).ToHashSet();
            bool In(Guid? id) => outsideOutreach ? id is null : id is { } g && (him.Contains(g) || vf.Contains(g));
            return new LocationSummaryDto
            {
                Location = name,
                OutsideOutreach = outsideOutreach,
                Outreaches = him.Count + vf.Count,
                HimPatients = patients.Where(p => p.Key is { } g && him.Contains(g)).Sum(p => p.Total),
                VisionFirstPatients = patients.Where(p => p.Key is { } g && vf.Contains(g)).Sum(p => p.Total),
                Patients = patients.Where(p => In(p.Key)).Sum(p => p.Total),
                PatientsThisMonth = patients.Where(p => In(p.Key)).Sum(p => p.ThisMonth),
                Visits = visits.Where(v => In(v.ProgramId)).Sum(v => v.Count),
                ActivityRegistrations = group.Sum(p => activity.GetValueOrDefault(p.Id))
            };
        }

        // Spelling differences in capitals or spaces are the same place, shown as it was last written.
        var placeNames = programs.Where(p => p.LocationKey != null)
            .GroupBy(p => p.LocationKey!)
            .ToDictionary(g => g.Key, g => ReportOutreach.Tidy(g.OrderByDescending(p => p.StartDate).First().Location!));
        var rows = programs
            .GroupBy(p => p.LocationKey)
            .Select(g => Row(g.Key is null ? null : placeNames[g.Key], false, g.ToList()))
            .Where(r => r.Outreaches > 0 || r.ActivityRegistrations > 0)
            .OrderByDescending(r => r.Patients)
            .ThenBy(r => r.Location)
            .ToList();
        var outside = Row(null, true, []);
        if (outside.Patients > 0 || outside.Visits > 0)
        {
            rows.Add(outside);
        }

        var key = ReportOutreach.KeyOf(location);
        _programIds = programType is null && key is null
            ? null
            : main.Where(p => (programType is null || p.Type == programType) && (key is null || p.LocationKey == key))
                .Select(p => p.Id)
                .ToList();

        return new ConsolidatedReportDto
        {
            Overview = await GetAsync(cancellationToken),
            Locations = rows,
            Outreaches = main
                .OrderBy(p => p.Status == CareProgramStatus.Active ? 0 : 1)
                .ThenByDescending(p => p.StartDate)
                .Select(p => new ReportOutreachDto
                {
                    Id = p.Id,
                    Name = p.Name,
                    ProgramType = p.Type,
                    Status = p.Status,
                    Location = p.LocationKey is { } place ? placeNames[place] : null,
                    StartDate = p.StartDate,
                    EndDate = p.EndDate
                })
                .ToList()
        };
    }

    private async Task<List<(Guid? ProgramId, int Count)>> CountVisitsByProgramAsync(CancellationToken ct)
    {
        var result = new List<(Guid?, int)>();

        async Task AddAsync<T>(IQueryable<T> records) where T : AuditEntity
        {
            var counts = await records.AsNoTracking()
                .Join(_db.Patients, e => EF.Property<Guid>(e, "PatientId"), p => p.Id, (e, p) => p.CareProgramId)
                .GroupBy(id => id)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync(ct);
            result.AddRange(counts.Select(c => (c.Key, c.Count)));
        }

        // The same records as the dashboard's encounter total.
        await AddAsync(_db.Triages.Where(e => !e.Archived));
        await AddAsync(_db.Consultations.Where(e => !e.Archived));
        await AddAsync(_db.PharmacyPrescriptions.Where(e => !e.Archived));
        await AddAsync(_db.Laboratories.Where(e => !e.Archived));
        await AddAsync(_db.DentalConsultations.Where(e => !e.Archived));
        await AddAsync(_db.Ancillaries.Where(e => !e.Archived));
        await AddAsync(_db.Optometrists.Where(e => !e.Archived));
        await AddAsync(_db.Ophthalmologists.Where(e => !e.Archived));
        await AddAsync(_db.ServiceRecords.Where(e => !e.Archived));
        return result;
    }

    private sealed record ReportOutreach(
        Guid Id, string Name, CareProgramType Type, CareProgramStatus Status, string? Location, DateTime StartDate, DateTime EndDate, bool Archived)
    {
        public string? LocationKey => KeyOf(Location);

        public static string? KeyOf(string? location) => string.IsNullOrWhiteSpace(location)
            ? null
            : Tidy(location).ToUpperInvariant();

        public static string Tidy(string location)
            => string.Join(' ', location.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public async Task<StakeholdersDashboardDto> GetAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var lastMonthStart = monthStart.AddMonths(-1);
        var trendStart = now.Date.AddDays(-(TrendDays - 1));

        var totalClients = await Patients.AsNoTracking().CountAsync(p => !p.Archived, cancellationToken);
        var newClientsThisMonth = await Patients.AsNoTracking()
            .CountAsync(p => !p.Archived && p.CreatedDate >= monthStart, cancellationToken);
        var newClientsLastMonth = await Patients.AsNoTracking()
            .CountAsync(p => !p.Archived && p.CreatedDate >= lastMonthStart && p.CreatedDate < monthStart, cancellationToken);

        var moduleCounts = await GetModuleCountsAsync(monthStart, lastMonthStart, cancellationToken);
        var totalEncounters = moduleCounts.Sum(m => m.Total);
        var encountersThisMonth = moduleCounts.Sum(m => m.ThisMonth);
        var encountersLastMonth = moduleCounts.Sum(m => m.LastMonth);

        var pendingPharmacy = await PharmacyPrescriptions.AsNoTracking()
            .CountAsync(p => !p.Archived && p.Status == DispensationStatus.PENDING, cancellationToken);
        var dispensedPharmacy = await PharmacyPrescriptions.AsNoTracking()
            .CountAsync(p => !p.Archived && p.Status == DispensationStatus.DISPENSED, cancellationToken);
        var totalPharmacy = pendingPharmacy + dispensedPharmacy + await PharmacyPrescriptions.AsNoTracking()
            .CountAsync(p => !p.Archived && p.Status == DispensationStatus.DECLINED, cancellationToken);

        var clientTrend = await GetDailyPatientCountsAsync(trendStart, cancellationToken);
        var activityTrend = await GetDailyActivityCountsAsync(trendStart, cancellationToken);

        var activityForecast = BuildForecast(activityTrend, today, ForecastDays);
        var clientForecast = BuildForecast(clientTrend, today, ForecastDays);

        var sexDistribution = await Patients.AsNoTracking()
            .Where(p => !p.Archived && p.Sex != null && p.Sex != "")
            .GroupBy(p => p.Sex!)
            .Select(g => new { Label = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var ageGroups = await Patients.AsNoTracking()
            .Where(p => !p.Archived)
            .Select(p => p.AgeUnit == "Years" ? p.Age :
                p.AgeUnit == "Months" ? p.Age / 12 :
                p.Age / 365)
            .ToListAsync(cancellationToken);

        var pharmacyBreakdown = await PharmacyPrescriptions.AsNoTracking()
            .Where(p => !p.Archived)
            .GroupBy(p => p.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var labSurveillance = await BuildLabSurveillanceAsync(cancellationToken);
        var pregnancySurveillance = await BuildPregnancySurveillanceAsync(cancellationToken);

        var avgEncounters = totalClients > 0 ? Math.Round((double)totalEncounters / totalClients, 1) : 0;
        var momGrowth = encountersLastMonth > 0
            ? Math.Round((encountersThisMonth - encountersLastMonth) / (double)encountersLastMonth * 100, 1)
            : encountersThisMonth > 0 ? 100 : 0;

        var busiest = moduleCounts.OrderByDescending(m => m.Total).FirstOrDefault();
        var fastestGrowing = moduleCounts
            .OrderByDescending(m => m.ThisMonth - m.LastMonth)
            .FirstOrDefault();

        var avgDaily = activityTrend.Count > 0
            ? Math.Round(activityTrend.Average(d => d.Count), 1)
            : 0;

        // MedReach's projection uses the exact average, as rounding it first moves the monthly figure.
        var projectedMonthlyEncounters = Math.Round(
            (_tenant.TenantId == Tenant.DefaultTenantId && activityTrend.Count > 0 ? activityTrend.Average(d => d.Count) : avgDaily) * 30, 0);
        var avgDailyClients = clientTrend.Count > 0 ? clientTrend.Average(d => d.Count) : 0;
        var projectedMonthlyClients = Math.Round(avgDailyClients * 30, 0);

        return new StakeholdersDashboardDto
        {
            GeneratedAt = now,
            Kpis = new StakeholdersKpiSummary
            {
                TotalClients = totalClients,
                NewClientsThisMonth = newClientsThisMonth,
                TotalEncounters = totalEncounters,
                EncountersThisMonth = encountersThisMonth,
                AvgEncountersPerClient = avgEncounters,
                PendingPharmacyOrders = pendingPharmacy,
                PharmacyDispenseRate = totalPharmacy > 0
                    ? Math.Round(dispensedPharmacy / (double)totalPharmacy * 100, 1)
                    : 0,
                ActiveModulesUsed = moduleCounts.Count(m => m.Total > 0),
                MonthOverMonthGrowthPercent = momGrowth
            },
            ModuleMetrics = moduleCounts,
            ActivityTrend = activityTrend,
            ClientRegistrationTrend = clientTrend,
            ActivityForecast = activityForecast,
            ClientForecast = clientForecast,
            SexDistribution = ToLabelCounts(sexDistribution.Select(x => (x.Label, x.Count)), totalClients),
            AgeGroupDistribution = ToAgeGroups(ageGroups, totalClients),
            PharmacyStatusBreakdown = ToLabelCounts(
                pharmacyBreakdown.Select(x => (x.Status.ToString(), x.Count)),
                totalPharmacy),
            LabSurveillance = labSurveillance,
            PregnancySurveillance = pregnancySurveillance,
            Insights = new OperationalInsightsDto
            {
                BusiestModule = busiest?.Module ?? "—",
                FastestGrowingModule = fastestGrowing?.Module ?? "—",
                AvgDailyEncounters = avgDaily,
                ProjectedMonthlyClients = projectedMonthlyClients,
                ProjectedMonthlyEncounters = projectedMonthlyEncounters,
                Summary = BuildSummary(
                    totalClients,
                    encountersThisMonth,
                    _tenant.TenantId == Tenant.DefaultTenantId && encountersLastMonth == 0 ? null : momGrowth,
                    pendingPharmacy,
                    projectedMonthlyEncounters,
                    labSurveillance,
                    pregnancySurveillance)
            }
        };
    }

    private async Task<LabSurveillanceSummaryDto> BuildLabSurveillanceAsync(CancellationToken ct)
    {
        var labs = await Laboratories.AsNoTracking()
            .Where(l => !l.Archived)
            .Join(
                Patients.AsNoTracking().Where(p => !p.Archived),
                lab => lab.PatientId,
                patient => patient.Id,
                (lab, patient) => new
                {
                    lab.TestName,
                    lab.Result,
                    lab.Note,
                    lab.CreatedDate,
                    PatientName = patient.FullName ?? "Unknown",
                    patient.ClientNumber
                })
            .ToListAsync(ct);

        var malariaPositives = labs.Count(l =>
            LaboratorySurveillanceHelper.IsMalariaTest(l.TestName) &&
            LaboratorySurveillanceHelper.IsPositiveResult(l.TestName, l.Result));
        var hivPositives = labs.Count(l =>
            LaboratorySurveillanceHelper.IsHivTest(l.TestName) &&
            LaboratorySurveillanceHelper.IsPositiveResult(l.TestName, l.Result));
        var tbPositives = labs.Count(l =>
            LaboratorySurveillanceHelper.IsTbTest(l.TestName) &&
            LaboratorySurveillanceHelper.IsPositiveResult(l.TestName, l.Result));

        var priorityTests = labs.Where(l =>
            LaboratorySurveillanceHelper.IsMalariaTest(l.TestName) ||
            LaboratorySurveillanceHelper.IsHivTest(l.TestName) ||
            LaboratorySurveillanceHelper.IsTbTest(l.TestName)).ToList();

        var totalPriorityPositives = malariaPositives + hivPositives + tbPositives;

        var recentAlerts = labs
            .Where(l => LaboratorySurveillanceHelper.IsPositiveResult(l.TestName, l.Result))
            .Where(l =>
                LaboratorySurveillanceHelper.IsMalariaTest(l.TestName) ||
                LaboratorySurveillanceHelper.IsHivTest(l.TestName) ||
                LaboratorySurveillanceHelper.IsTbTest(l.TestName))
            .OrderByDescending(l => l.CreatedDate)
            .Take(12)
            .Select(l => new LabSurveillanceAlertDto
            {
                PatientName = l.PatientName,
                ClientNumber = l.ClientNumber ?? "—",
                Category = LaboratorySurveillanceHelper.SurveillanceCategory(l.TestName),
                TestName = l.TestName ?? "—",
                Result = l.Result ?? "—",
                RecordedAt = l.CreatedDate
            })
            .ToList();

        return new LabSurveillanceSummaryDto
        {
            TotalLabTests = labs.Count,
            MalariaPositives = malariaPositives,
            HivPositives = hivPositives,
            TbPositives = tbPositives,
            TotalPriorityPositives = totalPriorityPositives,
            PriorityPositivityRate = priorityTests.Count > 0
                ? Math.Round(totalPriorityPositives / (double)priorityTests.Count * 100, 1)
                : 0,
            RecentAlerts = recentAlerts,
            PriorityTestBreakdown =
            [
                new LabelCountDto { Label = "Malaria", Count = malariaPositives },
                new LabelCountDto { Label = "HIV", Count = hivPositives },
                new LabelCountDto { Label = "TB", Count = tbPositives }
            ]
        };
    }

    private async Task<PregnancySurveillanceSummaryDto> BuildPregnancySurveillanceAsync(CancellationToken ct)
    {
        var pregnancyRecords = await Ancillaries.AsNoTracking()
            .Where(a => !a.Archived && a.PregnancyStatus != null && a.PregnancyStatus != "")
            .Where(a => a.PregnancyStatus!.ToLower().Contains("pregnan"))
            .Join(
                Patients.AsNoTracking().Where(p => !p.Archived),
                ancillary => ancillary.PatientId,
                patient => patient.Id,
                (ancillary, patient) => new
                {
                    ancillary.PatientId,
                    ancillary.PregnancyStatus,
                    PatientName = patient.FullName ?? "Unknown",
                    patient.ClientNumber
                })
            .ToListAsync(ct);

        var patientIds = pregnancyRecords.Select(p => p.PatientId).Distinct().ToList();
        var labs = await Laboratories.AsNoTracking()
            .Where(l => !l.Archived && patientIds.Contains(l.PatientId))
            .Select(l => new
            {
                l.PatientId,
                l.TestName,
                l.Result,
                l.Note
            })
            .ToListAsync(ct);

        var cases = pregnancyRecords
            .GroupBy(p => p.PatientId)
            .Select(group =>
            {
                var first = group.First();
                var patientLabs = labs.Where(l => l.PatientId == group.Key).ToList();
                return new PregnancyLabCaseDto
                {
                    PatientName = first.PatientName,
                    ClientNumber = first.ClientNumber ?? "—",
                    PregnancyStatus = first.PregnancyStatus ?? "Pregnant",
                    LabResults = patientLabs.Select(l => new PregnancyLabResultDto
                    {
                        TestName = l.TestName ?? "—",
                        Result = l.Result ?? "Pending",
                        Note = l.Note
                    }).ToList()
                };
            })
            .OrderBy(c => c.PatientName)
            .ToList();

        return new PregnancySurveillanceSummaryDto
        {
            PregnantWomenTracked = cases.Count,
            WithLabResults = cases.Count(c => c.LabResults.Count > 0),
            Cases = cases
        };
    }

    private async Task<List<ModuleMetricDto>> GetModuleCountsAsync(
        DateTime monthStart,
        DateTime lastMonthStart,
        CancellationToken ct)
    {
        var modules = new (string Name, string Icon, Func<Task<(int Total, int ThisMonth, int LastMonth)>> Query)[]
        {
            ("Triage", "bi-heart-pulse", () => CountModuleAsync(Triages, monthStart, lastMonthStart, ct)),
            ("Consultations", "bi-clipboard2-pulse", () => CountModuleAsync(Consultations, monthStart, lastMonthStart, ct)),
            ("Pharmacy", "bi-capsule", () => CountModuleAsync(PharmacyPrescriptions, monthStart, lastMonthStart, ct)),
            ("Laboratory", "bi-droplet", () => CountModuleAsync(Laboratories, monthStart, lastMonthStart, ct)),
            ("Dental", "bi-emoji-smile", () => CountModuleAsync(DentalConsultations, monthStart, lastMonthStart, ct)),
            ("Ancillary", "bi-plus-circle", () => CountModuleAsync(Ancillaries, monthStart, lastMonthStart, ct)),
            ("Optometrist", "bi-eye", () => CountModuleAsync(Optometrists, monthStart, lastMonthStart, ct)),
            ("Ophthalmologist", "bi-eye-fill", () => CountModuleAsync(Ophthalmologists, monthStart, lastMonthStart, ct))
        };
        if (_tenant.TenantId == Tenant.DefaultTenantId)
        {
            modules = [.. modules, .. ServiceForms.All.Select(form => (form.Title, form.Icon,
                (Func<Task<(int Total, int ThisMonth, int LastMonth)>>)(() =>
                {
                    var module = Enum.Parse<AppModule>(form.Module);
                    return CountModuleAsync(ServiceRecords.Where(r => r.Module == module), monthStart, lastMonthStart, ct);
                })))];
        }

        var results = new List<ModuleMetricDto>();
        foreach (var (name, icon, query) in modules)
        {
            var (total, thisMonth, lastMonth) = await query();
            results.Add(new ModuleMetricDto
            {
                Module = name,
                Icon = icon,
                Total = total,
                ThisMonth = thisMonth,
                LastMonth = lastMonth
            });
        }

        var grandTotal = results.Sum(r => r.Total);
        foreach (var r in results)
        {
            r.SharePercent = grandTotal > 0 ? Math.Round(r.Total / (double)grandTotal * 100, 1) : 0;
        }

        return results;
    }

    private static async Task<(int Total, int ThisMonth, int LastMonth)> CountModuleAsync<T>(
        IQueryable<T> query,
        DateTime monthStart,
        DateTime lastMonthStart,
        CancellationToken ct) where T : AuditEntity
    {
        query = query.Where(e => !e.Archived);
        var total = await query.CountAsync(ct);
        var thisMonth = await query.CountAsync(e => e.CreatedDate >= monthStart, ct);
        var lastMonth = await query.CountAsync(
            e => e.CreatedDate >= lastMonthStart && e.CreatedDate < monthStart, ct);
        return (total, thisMonth, lastMonth);
    }

    private async Task<List<DailyCountDto>> GetDailyPatientCountsAsync(DateTime start, CancellationToken ct)
    {
        var raw = await Patients.AsNoTracking()
            .Where(p => !p.Archived && p.CreatedDate >= start)
            .GroupBy(p => p.CreatedDate!.Value.Date)
            .Select(g => new DailyCountDto
            {
                Date = DateOnly.FromDateTime(g.Key),
                Count = g.Count()
            })
            .ToListAsync(ct);

        return FillDateRange(raw, DateOnly.FromDateTime(start), DateOnly.FromDateTime(DateTime.UtcNow.Date));
    }

    private async Task<List<DailyCountDto>> GetDailyActivityCountsAsync(DateTime start, CancellationToken ct)
    {
        var dates = new Dictionary<DateOnly, int>();

        await AccumulateDailyAsync(Triages.Where(t => !t.Archived), start, dates, ct);
        await AccumulateDailyAsync(Consultations.Where(c => !c.Archived), start, dates, ct);
        await AccumulateDailyAsync(PharmacyPrescriptions.Where(p => !p.Archived), start, dates, ct);
        await AccumulateDailyAsync(Laboratories.Where(l => !l.Archived), start, dates, ct);
        await AccumulateDailyAsync(DentalConsultations.Where(d => !d.Archived), start, dates, ct);
        await AccumulateDailyAsync(Ancillaries.Where(a => !a.Archived), start, dates, ct);
        await AccumulateDailyAsync(Optometrists.Where(o => !o.Archived), start, dates, ct);
        await AccumulateDailyAsync(Ophthalmologists.Where(o => !o.Archived), start, dates, ct);
        await AccumulateDailyAsync(ServiceRecords.Where(r => !r.Archived), start, dates, ct);
        if (_tenant.TenantId != Tenant.DefaultTenantId)
        {
            // MedReach's encounters are service records only, so that the trend and the projection match the total.
            await AccumulateDailyAsync(Patients.Where(p => !p.Archived), start, dates, ct);
        }

        var startDate = DateOnly.FromDateTime(start);
        var endDate = DateOnly.FromDateTime(DateTime.UtcNow.Date);
        var result = new List<DailyCountDto>();
        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            dates.TryGetValue(d, out var count);
            result.Add(new DailyCountDto { Date = d, Count = count });
        }

        return result;
    }

    private static async Task AccumulateDailyAsync<T>(
        IQueryable<T> query,
        DateTime start,
        Dictionary<DateOnly, int> dates,
        CancellationToken ct) where T : AuditEntity
    {
        var daily = await query
            .Where(e => e.CreatedDate >= start)
            .GroupBy(e => e.CreatedDate!.Value.Date)
            .Select(g => new { Date = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        foreach (var item in daily)
        {
            var date = DateOnly.FromDateTime(item.Date);
            dates[date] = dates.GetValueOrDefault(date) + item.Count;
        }
    }

    private static List<DailyCountDto> FillDateRange(List<DailyCountDto> raw, DateOnly start, DateOnly end)
    {
        var lookup = raw.ToDictionary(r => r.Date, r => r.Count);
        var result = new List<DailyCountDto>();
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            lookup.TryGetValue(d, out var count);
            result.Add(new DailyCountDto { Date = d, Count = count });
        }

        return result;
    }

    private static List<ForecastPointDto> BuildForecast(List<DailyCountDto> history, DateOnly today, int forecastDays)
    {
        var basis = history.TakeLast(ForecastBasisDays).ToList();
        if (basis.Count == 0)
        {
            return Enumerable.Range(1, forecastDays)
                .Select(i => new ForecastPointDto
                {
                    Date = today.AddDays(i),
                    Projected = 0,
                    IsForecast = true
                })
                .ToList();
        }

        var n = basis.Count;
        var sumX = basis.Select((_, i) => i).Sum();
        var sumY = basis.Sum(b => b.Count);
        var sumXY = basis.Select((b, i) => i * b.Count).Sum();
        var sumX2 = basis.Select((_, i) => i * i).Sum();
        var denom = n * sumX2 - sumX * sumX;
        var slope = denom != 0 ? (n * sumXY - sumX * sumY) / (double)denom : 0;
        var intercept = (sumY - slope * sumX) / n;

        var forecast = new List<ForecastPointDto>();
        for (var i = 1; i <= forecastDays; i++)
        {
            var projected = Math.Max(0, intercept + slope * (n - 1 + i));
            forecast.Add(new ForecastPointDto
            {
                Date = today.AddDays(i),
                Projected = Math.Round(projected, 1),
                IsForecast = true
            });
        }

        return forecast;
    }

    private static List<LabelCountDto> ToLabelCounts(IEnumerable<(string Label, int Count)> items, int total)
    {
        return items
            .OrderByDescending(i => i.Count)
            .Select(i => new LabelCountDto
            {
                Label = i.Label,
                Count = i.Count,
                Percent = total > 0 ? Math.Round(i.Count / (double)total * 100, 1) : 0
            })
            .ToList();
    }

    private static List<LabelCountDto> ToAgeGroups(List<int> agesInYears, int totalClients)
    {
        var groups = new (string Label, Func<int, bool> Match)[]
        {
            ("0–17", a => a < 18),
            ("18–35", a => a >= 18 && a <= 35),
            ("36–55", a => a >= 36 && a <= 55),
            ("56+", a => a >= 56)
        };

        return groups.Select(g => new LabelCountDto
        {
            Label = g.Label,
            Count = agesInYears.Count(g.Match),
            Percent = totalClients > 0
                ? Math.Round(agesInYears.Count(g.Match) / (double)totalClients * 100, 1)
                : 0
        }).ToList();
    }

    private static string BuildSummary(
        int clients,
        int encountersThisMonth,
        double? momGrowth,
        int pendingPharmacy,
        double projectedEncounters,
        LabSurveillanceSummaryDto labSurveillance,
        PregnancySurveillanceSummaryDto pregnancySurveillance)
    {
        var growthText = momGrowth switch
        {
            null => "none last month",
            >= 0 => $"up {momGrowth}% vs last month",
            _ => $"down {Math.Abs(momGrowth.Value)}% vs last month"
        };
        var pharmacyNote = pendingPharmacy > 0
            ? $" {pendingPharmacy} pharmacy order(s) pending dispensation."
            : " Pharmacy queue is clear.";
        var surveillanceNote =
            $" Priority lab findings: {labSurveillance.MalariaPositives} malaria, {labSurveillance.HivPositives} HIV, and {labSurveillance.TbPositives} TB positive result(s)." +
            $" Antenatal surveillance covers {pregnancySurveillance.PregnantWomenTracked} pregnant patient(s) with lab results for {pregnancySurveillance.WithLabResults}.";
        return $"The platform serves {clients} registered patient(s) with {encountersThisMonth} encounter(s) this month ({growthText}). " +
               $"Based on recent activity, projected monthly volume is ~{projectedEncounters:0} encounters.{pharmacyNote}{surveillanceNote}";
    }
}
