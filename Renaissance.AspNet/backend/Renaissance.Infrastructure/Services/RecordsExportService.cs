using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Infrastructure.Services;

public sealed class RecordsExportService : IRecordsExportService
{
    private const string HeaderColor = "#0D6E6E";
    private const string AccentColor = "#E6F4F4";

    private static readonly IReadOnlyList<ExportModuleInfoDto> ModuleCatalog =
    [
        new() { Module = ExportRecordModule.Clients, Name = "Patients", Description = "Registered outpatient patients" },
        new() { Module = ExportRecordModule.Triage, Name = "Triage", Description = "Vitals and medical history" },
        new() { Module = ExportRecordModule.Consultations, Name = "Consultations", Description = "Diagnosis, treatment, referrals, ITN" },
        new() { Module = ExportRecordModule.Pharmacy, Name = "Pharmacy", Description = "Prescriptions and dispensation" },
        new() { Module = ExportRecordModule.Laboratory, Name = "Laboratory", Description = "Tests and results" },
        new() { Module = ExportRecordModule.Dental, Name = "Dental", Description = "Dental consultations" },
        new() { Module = ExportRecordModule.Ancillary, Name = "Ancillary", Description = "Ancillary services" },
        new() { Module = ExportRecordModule.Optometrists, Name = "Optometrists", Description = "Optometry exams" },
        new() { Module = ExportRecordModule.Ophthalmologists, Name = "Ophthalmologists", Description = "Ophthalmology care" },
        new() { Module = ExportRecordModule.Referrals, Name = "Referrals", Description = "Cross-module referral queue history" },
        new() { Module = ExportRecordModule.SecondaryOutreach, Name = "Secondary outreach", Description = "Secondary program registrations (deworming, ITN, etc.)" },
        .. ServiceForms.All.Select(f => new ExportModuleInfoDto
        {
            Module = Enum.Parse<ExportRecordModule>(f.Module), Name = f.Title, Description = f.Intro
        })
    ];

    /// <summary>MedReach's own service points are not offered to other organizations.</summary>
    private IReadOnlyList<ExportModuleInfoDto> Offered => _tenant.TenantId == Tenant.DefaultTenantId
        ? ModuleCatalog
        : ModuleCatalog.Where(m => ServiceForms.Find(m.Module.ToString()) is null).ToList();

    private readonly IApplicationDbContext _db;
    private readonly ITenantContext _tenant;

    public RecordsExportService(IApplicationDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public IReadOnlyList<ExportModuleInfoDto> GetModules() => Offered;

    public async Task<IReadOnlyList<ExportOutreachOptionDto>> GetOutreachOptionsAsync(CancellationToken cancellationToken = default)
    {
        return await _db.CarePrograms.AsNoTracking()
            .OrderBy(p => p.ProgramType)
            .ThenBy(p => p.Name)
            .Select(p => new ExportOutreachOptionDto
            {
                Id = p.Id,
                Name = p.Name,
                ProgramType = p.ProgramType.ToString(),
                Status = p.Status.ToString()
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<ExportPreviewDto> PreviewAsync(ExportRecordsRequest request, CancellationToken cancellationToken = default)
    {
        var modules = ResolveModules(request);
        var context = await BuildContextAsync(request, cancellationToken);
        var counts = new List<ExportModuleCountDto>();

        foreach (var module in modules)
        {
            var count = await CountModuleAsync(module, context, cancellationToken);
            counts.Add(new ExportModuleCountDto
            {
                Module = module,
                Name = ModuleCatalog.First(m => m.Module == module).Name,
                Count = count
            });
        }

        return new ExportPreviewDto
        {
            Modules = counts,
            TotalRecords = counts.Sum(c => c.Count)
        };
    }

    public async Task<ExportFileResult> ExportAsync(ExportRecordsRequest request, string exportedBy, CancellationToken cancellationToken = default)
    {
        var modules = ResolveModules(request);
        var context = await BuildContextAsync(request, cancellationToken);
        var preview = new List<ExportModuleCountDto>();

        using var workbook = new XLWorkbook();
        workbook.Properties.Author = exportedBy;
        workbook.Properties.Title = "MedReach Clinical Export";
        workbook.Properties.Subject = "Filtered module records export";

        var summary = workbook.Worksheets.Add("Summary");
        WriteSummarySheet(summary, request, exportedBy, modules, context);

        foreach (var module in modules)
        {
            var count = await AddModuleSheetAsync(workbook, module, context, cancellationToken);
            preview.Add(new ExportModuleCountDto
            {
                Module = module,
                Name = ModuleCatalog.First(m => m.Module == module).Name,
                Count = count
            });
        }

        WriteSummaryCounts(summary, preview);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        var tenantId = _tenant.TenantId ?? Tenant.DefaultTenantId;
        var facility = await _db.HospitalSettings.AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .Select(s => s.FacilityName)
            .FirstOrDefaultAsync(cancellationToken);

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmm");
        var prefix = string.IsNullOrWhiteSpace(facility) ? "medreach" : Slugify(facility);
        var fileName = $"{prefix}-export-{stamp}.xlsx";

        return new ExportFileResult(
            stream.ToArray(),
            fileName,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private List<ExportRecordModule> ResolveModules(ExportRecordsRequest request)
        => request.Modules.Count == 0
            ? Offered.Select(m => m.Module).ToList()
            : request.Modules.Distinct().Where(m => Offered.Any(o => o.Module == m)).OrderBy(m => (int)m).ToList();

    private async Task<ExportContext> BuildContextAsync(ExportRecordsRequest request, CancellationToken cancellationToken)
    {
        CareProgram? selectedProgram = null;
        if (request.OutreachScope == ExportOutreachScope.CareProgram && request.CareProgramId.HasValue)
        {
            selectedProgram = await _db.CarePrograms.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.CareProgramId.Value, cancellationToken);
        }

        var patientQuery = _db.Patients.AsNoTracking();
        if (!request.IncludeArchived)
        {
            patientQuery = patientQuery.Where(p => !p.Archived);
        }

        if (!string.IsNullOrWhiteSpace(request.ClientSearch))
        {
            var term = request.ClientSearch.Trim();
            patientQuery = patientQuery.Where(p =>
                p.ClientNumber.Contains(term) ||
                p.FullName.Contains(term));
        }

        patientQuery = ApplyOutreachPatientFilter(patientQuery, request, selectedProgram);

        var patients = await patientQuery.ToDictionaryAsync(p => p.Id, cancellationToken);
        var patientIds = patients.Keys.ToList();
        var medReach = _tenant.TenantId == Tenant.DefaultTenantId;
        var toDate = request.ToDate is not { } last ? (DateTime?)null
            : (medReach ? NigeriaTime.StartOfDayUtc(last.AddDays(1)) : last.Date.AddDays(1)).AddTicks(-1);

        var programs = await _db.CarePrograms.AsNoTracking()
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        return new ExportContext(request, patients, patientIds, toDate, selectedProgram, programs,
            medReach, medReach ? await StaffNames.LoadAsync(_db, Tenant.DefaultTenantId, cancellationToken) : []);
    }

    private static IQueryable<Patient> ApplyOutreachPatientFilter(
        IQueryable<Patient> query,
        ExportRecordsRequest request,
        CareProgram? selectedProgram)
    {
        return request.OutreachScope switch
        {
            ExportOutreachScope.FacilityOnly => query.Where(p => p.CareProgramId == null),
            ExportOutreachScope.CareProgram when request.CareProgramId.HasValue =>
                selectedProgram?.ProgramType == CareProgramType.Secondary
                    ? query.Where(p => false)
                    : query.Where(p => p.CareProgramId == request.CareProgramId),
            ExportOutreachScope.HealthInMotion => query.Where(p => p.CareProgram != null && p.CareProgram.ProgramType == CareProgramType.Primary),
            ExportOutreachScope.VisionFirstPlus => query.Where(p => p.CareProgram != null && p.CareProgram.ProgramType == CareProgramType.VisionFirstPlus),
            _ => query
        };
    }

    private async Task<int> CountModuleAsync(ExportRecordModule module, ExportContext context, CancellationToken cancellationToken)
        => module switch
        {
            ExportRecordModule.Clients => await FilterPatientsQuery(context).CountAsync(cancellationToken),
            ExportRecordModule.Triage => await FilterClinical(_db.Triages.AsNoTracking(), context).CountAsync(cancellationToken),
            ExportRecordModule.Consultations => await FilterClinical(_db.Consultations.AsNoTracking(), context).CountAsync(cancellationToken),
            ExportRecordModule.Pharmacy => await FilterClinical(_db.PharmacyPrescriptions.AsNoTracking(), context).CountAsync(cancellationToken),
            ExportRecordModule.Laboratory => await FilterClinical(_db.Laboratories.AsNoTracking(), context).CountAsync(cancellationToken),
            ExportRecordModule.Dental => await FilterClinical(_db.DentalConsultations.AsNoTracking(), context).CountAsync(cancellationToken),
            ExportRecordModule.Ancillary => await FilterClinical(_db.Ancillaries.AsNoTracking(), context).CountAsync(cancellationToken),
            ExportRecordModule.Optometrists => await FilterClinical(_db.Optometrists.AsNoTracking(), context).CountAsync(cancellationToken),
            ExportRecordModule.Ophthalmologists => await FilterClinical(_db.Ophthalmologists.AsNoTracking(), context).CountAsync(cancellationToken),
            ExportRecordModule.Referrals => await FilterClinical(_db.Referrals.AsNoTracking(), context).CountAsync(cancellationToken),
            ExportRecordModule.SecondaryOutreach => await FilterSecondaryOutreach(context).CountAsync(cancellationToken),
            _ when ServiceForms.Find(module.ToString()) is not null => await ServiceQuery(module, context).CountAsync(cancellationToken),
            _ => 0
        };

    private async Task<int> AddModuleSheetAsync(XLWorkbook workbook, ExportRecordModule module, ExportContext context, CancellationToken cancellationToken)
        => module switch
        {
            ExportRecordModule.Clients => await WriteClientsSheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.Triage => await WriteTriageSheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.Consultations => await WriteConsultationsSheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.Pharmacy => await WritePharmacySheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.Laboratory => await WriteLaboratorySheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.Dental => await WriteDentalSheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.Ancillary => await WriteAncillarySheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.Optometrists => await WriteOptometristsSheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.Ophthalmologists => await WriteOphthalmologistsSheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.Referrals => await WriteReferralsSheetAsync(workbook, context, cancellationToken),
            ExportRecordModule.SecondaryOutreach => await WriteSecondaryOutreachSheetAsync(workbook, context, cancellationToken),
            _ when ServiceForms.Find(module.ToString()) is { } form => await WriteServiceSheetAsync(workbook, module, form, context, cancellationToken),
            _ => 0
        };

    private IQueryable<ServiceRecord> ServiceQuery(ExportRecordModule module, ExportContext context)
    {
        var station = Enum.Parse<AppModule>(module.ToString());
        return FilterClinical(_db.ServiceRecords.AsNoTracking().Where(r => r.Module == station), context);
    }

    /// <summary>One column per question of the service point's form.</summary>
    private async Task<int> WriteServiceSheetAsync(
        XLWorkbook workbook, ExportRecordModule module, ServiceForm form, ExportContext context, CancellationToken cancellationToken)
    {
        // A "please specify" answer is shown in place of "Others".
        var fields = form.Fields.Where(f => f.WhenValue != ServiceForms.Others).ToList();
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context),
            .. fields.Select(f => f.Unit is null ? f.Label : $"{f.Label} ({f.Unit})"),
            .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, form.Title, headers);
        var rows = await ServiceQuery(module, context).OrderByDescending(r => r.CreatedDate).ToListAsync(cancellationToken);
        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            foreach (var field in fields)
            {
                var answer = ServiceForms.Display(field, item.Answers);
                ws.Cell(row, c++).Value = field.Kind == FormFieldKind.Number && int.TryParse(answer, out var number) ? number : answer;
            }

            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private static string[] MedReachOnly(ExportContext context, params string[] headers) => context.ShowsLocation ? headers : [];

    private IQueryable<Patient> FilterPatientsQuery(ExportContext context)
    {
        var query = _db.Patients.AsNoTracking();

        if (!context.Request.IncludeArchived)
        {
            query = query.Where(p => !p.Archived);
        }

        if (!string.IsNullOrWhiteSpace(context.Request.ClientSearch))
        {
            var term = context.Request.ClientSearch.Trim();
            query = query.Where(p => p.ClientNumber.Contains(term) || p.FullName.Contains(term));
        }

        if (context.FromDate.HasValue)
        {
            query = query.Where(p => p.CreatedDate >= context.FromDate);
        }

        if (context.ToDate.HasValue)
        {
            query = query.Where(p => p.CreatedDate <= context.ToDate);
        }

        query = ApplyOutreachPatientFilter(query, context.Request, context.SelectedProgram);

        return query.OrderBy(p => p.ClientNumber);
    }

    private IQueryable<SecondaryOutreachRegistration> FilterSecondaryOutreach(ExportContext context)
    {
        var query = _db.SecondaryOutreachRegistrations.AsNoTracking();

        if (!context.Request.IncludeArchived)
        {
            query = query.Where(r => !r.Archived);
        }

        if (context.FromDate.HasValue)
        {
            query = query.Where(r => r.CreatedDate >= context.FromDate);
        }

        if (context.ToDate.HasValue)
        {
            query = query.Where(r => r.CreatedDate <= context.ToDate);
        }

        if (!string.IsNullOrWhiteSpace(context.Request.ClientSearch))
        {
            var term = context.Request.ClientSearch.Trim();
            query = query.Where(r =>
                r.FullName.Contains(term) ||
                (r.RegistrationCode != null && r.RegistrationCode.Contains(term)));
        }

        // Side activities (deworming, nets) belong to Vision First Plus.
        if (context.Request.OutreachScope is ExportOutreachScope.FacilityOnly or ExportOutreachScope.HealthInMotion)
        {
            return query.Where(r => false);
        }

        if (context.Request.OutreachScope == ExportOutreachScope.CareProgram && context.Request.CareProgramId.HasValue)
        {
            query = query.Where(r => r.CareProgramId == context.Request.CareProgramId);
        }

        return query;
    }

    private IQueryable<T> FilterClinical<T>(IQueryable<T> query, ExportContext context) where T : AuditEntity
    {
        if (!context.Request.IncludeArchived)
        {
            query = query.Where(e => !e.Archived);
        }

        if (context.FromDate.HasValue)
        {
            query = query.Where(e => e.CreatedDate >= context.FromDate);
        }

        if (context.ToDate.HasValue)
        {
            query = query.Where(e => e.CreatedDate <= context.ToDate);
        }

        // No matching patients means no records, never everyone's.
        return query.Where(e => context.PatientIds.Contains(EF.Property<Guid>(e, "PatientId")));
    }

    private async Task<int> WriteClientsSheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Full Name", .. OutreachHeaders(context, "Care Program"), "Age", "Age Unit", "Sex", "Marital Status", "Tribe", "Religion",
            "Occupation", "Education", .. MedReachOnly(context, "Average Monthly Income (NGN)"), "Address", "Phone", .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Patients", headers);
        var rows = await FilterPatientsQuery(context).ToListAsync(cancellationToken);
        var row = 2;

        foreach (var p in rows)
        {
            var c = 1;
            ws.Cell(row, c++).Value = p.ClientNumber;
            ws.Cell(row, c++).Value = p.FullName;
            WriteOutreachCells(ws, row, ref c, context, p.CareProgramId, nameAlways: true);
            ws.Cell(row, c++).Value = p.Age;
            ws.Cell(row, c++).Value = p.AgeUnit;
            ws.Cell(row, c++).Value = p.Sex;
            ws.Cell(row, c++).Value = p.MaritalStatus ?? "";
            ws.Cell(row, c++).Value = p.Tribe ?? "";
            ws.Cell(row, c++).Value = p.Religion ?? "";
            ws.Cell(row, c++).Value = p.Occupation ?? "";
            ws.Cell(row, c++).Value = p.Education ?? "";
            if (context.ShowsLocation)
            {
                ws.Cell(row, c++).Value = p.MonthlyIncome;
            }

            ws.Cell(row, c++).Value = p.Address ?? "";
            ws.Cell(row, c++).Value = p.PhoneNumber ?? "";
            WriteAuditCells(ws, row, ref c, p, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WriteTriageSheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context), "Diabetes", "Asthma", "Sickle Cell", "Smoking", "Weight (kg)", "Height (cm)",
            "Temperature (°C)", "Systolic BP", "Diastolic BP", "Pulse", "Respiratory Rate",
            .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Triage", headers);
        var rows = await FilterClinical(_db.Triages.AsNoTracking(), context)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            ws.Cell(row, c++).Value = FormatBool(item.Diabetes);
            ws.Cell(row, c++).Value = FormatBool(item.Asthma);
            ws.Cell(row, c++).Value = FormatBool(item.SickleCell);
            ws.Cell(row, c++).Value = FormatBool(item.Smoking);
            ws.Cell(row, c++).Value = item.Weight;
            ws.Cell(row, c++).Value = item.Height;
            ws.Cell(row, c++).Value = item.Temperature;
            ws.Cell(row, c++).Value = item.SystolicBp;
            ws.Cell(row, c++).Value = item.DiastolicBp;
            ws.Cell(row, c++).Value = item.PulseRate;
            ws.Cell(row, c++).Value = item.RespiratoryRate;
            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WriteConsultationsSheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context), "Diagnoses", "Treatments", "Services Referred", "Other Diagnoses", "Other Treatments",
            "Referred", "ITN Ordered", "ITN Dispensed", .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Consultations", headers);
        var rows = await FilterClinical(_db.Consultations.AsNoTracking(), context)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            ws.Cell(row, c++).Value = JoinList(item.Diagnoses);
            ws.Cell(row, c++).Value = JoinList(item.Treatments);
            ws.Cell(row, c++).Value = JoinList(item.ServicesReferred);
            ws.Cell(row, c++).Value = JoinList(item.OthersDiagnosis);
            ws.Cell(row, c++).Value = JoinList(item.OthersTreatment);
            ws.Cell(row, c++).Value = FormatBool(item.Referred);
            ws.Cell(row, c++).Value = FormatBool(item.ItnOrder);
            ws.Cell(row, c++).Value = FormatBool(item.ItnDispense);
            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WritePharmacySheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context), "Drug Category", "Drug Name", "Dosage", "Frequency", "Duration",
            "Status", "Dispensed", "Quantity Dispensed", "Dispensation Note",
            .. MedReachOnly(context, "Quantity Prescribed", "Days Supplied", "Substituted", "Drug Given Instead", "Dose Of Drug Given Instead",
                "Reason For Substitution", "Dispensed By", "Dispensed Date", "Consultation Date"),
            .. AuditHeaders(context)
        ];

        var visits = context.ShowsLocation
            ? await _db.Consultations.AsNoTracking().Where(c => context.PatientIds.Contains(c.PatientId))
                .Select(c => new { c.Id, c.CreatedDate }).ToDictionaryAsync(c => c.Id, c => c.CreatedDate, cancellationToken)
            : [];
        var ws = CreateSheet(workbook, "Pharmacy", headers);
        var rows = await FilterClinical(_db.PharmacyPrescriptions.AsNoTracking(), context)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            ws.Cell(row, c++).Value = item.DrugCategory ?? "";
            ws.Cell(row, c++).Value = item.DrugName ?? "";
            ws.Cell(row, c++).Value = item.Dosage ?? "";
            ws.Cell(row, c++).Value = item.Frequency ?? "";
            ws.Cell(row, c++).Value = item.Duration ?? "";
            ws.Cell(row, c++).Value = item.Status.ToString();
            ws.Cell(row, c++).Value = item.Dispensed ? "Yes" : "No";
            ws.Cell(row, c++).Value = item.QuantityDispensed;
            ws.Cell(row, c++).Value = item.DispensationNote ?? "";
            if (context.ShowsLocation)
            {
                ws.Cell(row, c++).Value = item.QuantityPrescribed;
                ws.Cell(row, c++).Value = item.DaysSupplied;
                ws.Cell(row, c++).Value = item.Status == DispensationStatus.DISPENSED ? FormatBool(item.Substituted) : "";
                ws.Cell(row, c++).Value = item.SubstituteDrug ?? "";
                ws.Cell(row, c++).Value = item.SubstituteDose ?? "";
                ws.Cell(row, c++).Value = item.SubstituteReason ?? "";
                ws.Cell(row, c++).Value = context.StaffName(item.DispensedBy);
                ws.Cell(row, c++).Value = context.Time(item.DispensedDate);
                ws.Cell(row, c++).Value = item.ConsultationId is { } visit && visits.TryGetValue(visit, out var date) ? context.Time(date) : (DateTime?)null;
            }

            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WriteLaboratorySheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context), "Test Name", "Result", "Note",
            .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Laboratory", headers);
        var rows = await FilterClinical(_db.Laboratories.AsNoTracking(), context)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            ws.Cell(row, c++).Value = item.TestName ?? "";
            ws.Cell(row, c++).Value = item.Result ?? "";
            ws.Cell(row, c++).Value = item.Note ?? "";
            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WriteDentalSheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context), "Diagnoses", "Treatments", "Dispensed Items", "Services Referred",
            "Other Diagnoses", "Other Treatments", "Referred",
            .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Dental", headers);
        var rows = await FilterClinical(_db.DentalConsultations.AsNoTracking(), context)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            ws.Cell(row, c++).Value = JoinList(item.Diagnoses);
            ws.Cell(row, c++).Value = JoinList(item.Treatments);
            ws.Cell(row, c++).Value = JoinList(item.DispensedItems);
            ws.Cell(row, c++).Value = JoinList(item.ServicesReferred);
            ws.Cell(row, c++).Value = JoinList(item.OthersDiagnosis);
            ws.Cell(row, c++).Value = JoinList(item.OthersTreatment);
            ws.Cell(row, c++).Value = FormatBool(item.Referred);
            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WriteAncillarySheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context), "Services", "Pregnancy Status",
            .. MedReachOnly(context, "Condoms Dispensed", "Deworming Administered", "ITN Dispensed"),
            .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Ancillary", headers);
        var rows = await FilterClinical(_db.Ancillaries.AsNoTracking(), context)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            ws.Cell(row, c++).Value = JoinList(item.Services);
            ws.Cell(row, c++).Value = item.PregnancyStatus ?? "";
            if (context.ShowsLocation)
            {
                ws.Cell(row, c++).Value = item.CondomsDispensed;
                ws.Cell(row, c++).Value = FormatBool(item.DewormingGiven);
                ws.Cell(row, c++).Value = FormatBool(item.NetDispensed);
            }

            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WriteOptometristsSheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context), "VA Right", "VA Left", "Diagnoses", "Treatments", "Services", "Medications",
            "Glasses Dispensed", "Referred",
            .. MedReachOnly(context, "Tonometry Right (mmHg)", "Tonometry Left (mmHg)", "Recommended Surgery", "Surgery Accepted", "Reason For Refusal"),
            .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Optometrists", headers);
        var rows = await FilterClinical(_db.Optometrists.AsNoTracking(), context)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            ws.Cell(row, c++).Value = item.VisualAcuityRight ?? "";
            ws.Cell(row, c++).Value = item.VisualAcuityLeft ?? "";
            ws.Cell(row, c++).Value = JoinList(item.Diagnoses);
            ws.Cell(row, c++).Value = JoinList(item.Treatments);
            ws.Cell(row, c++).Value = JoinList(item.Services);
            ws.Cell(row, c++).Value = JoinList(item.Medications);
            ws.Cell(row, c++).Value = FormatBool(item.GlassesDispensed);
            ws.Cell(row, c++).Value = FormatBool(item.Referred);
            if (context.ShowsLocation)
            {
                ws.Cell(row, c++).Value = item.TonometryRight;
                ws.Cell(row, c++).Value = item.TonometryLeft;
                ws.Cell(row, c++).Value = item.RecommendedSurgery ?? "";
                ws.Cell(row, c++).Value = FormatBool(item.SurgeryAccepted);
                ws.Cell(row, c++).Value = item.SurgeryRefusalReason ?? "";
            }

            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WriteOphthalmologistsSheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context), "Diagnoses", "Treatments", "Surgeries", "Other Diagnoses", "Other Treatments", "Other Surgery",
            "VA Right", "VA Left", "Glasses Dispensed", "Referred",
            .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Ophthalmologists", headers);
        var rows = await FilterClinical(_db.Ophthalmologists.AsNoTracking(), context)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            ws.Cell(row, c++).Value = JoinList(item.Diagnoses);
            ws.Cell(row, c++).Value = JoinList(item.Treatments);
            ws.Cell(row, c++).Value = JoinList(item.Surgeries);
            ws.Cell(row, c++).Value = JoinList(item.OthersDiagnosis);
            ws.Cell(row, c++).Value = JoinList(item.OthersTreatment);
            ws.Cell(row, c++).Value = JoinList(item.OtherSurgery);
            ws.Cell(row, c++).Value = item.VisualAcuityRight ?? "";
            ws.Cell(row, c++).Value = item.VisualAcuityLeft ?? "";
            ws.Cell(row, c++).Value = FormatBool(item.GlassesDispensed);
            ws.Cell(row, c++).Value = FormatBool(item.Referred);
            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WriteReferralsSheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            "Patient Number", "Patient Name", .. OutreachHeaders(context), "From Module", "To Module", "Status", "Priority", "Notes",
            "Attended By", "Attended Date", "Completed By", "Completed Date", "Cancelled Reason",
            .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Referrals", headers);
        var rows = await FilterClinical(_db.Referrals.AsNoTracking(), context)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var patient = context.Patients.GetValueOrDefault(item.PatientId);
            var c = 1;
            ws.Cell(row, c++).Value = patient?.ClientNumber ?? "";
            ws.Cell(row, c++).Value = patient?.FullName ?? "";
            WriteOutreachCells(ws, row, ref c, context, patient?.CareProgramId);
            ws.Cell(row, c++).Value = AppModuleCatalog.DisplayName(item.SourceModule);
            ws.Cell(row, c++).Value = AppModuleCatalog.DisplayName(item.TargetModule);
            ws.Cell(row, c++).Value = item.Status.ToString();
            ws.Cell(row, c++).Value = item.Priority.ToString();
            ws.Cell(row, c++).Value = item.Notes ?? "";
            ws.Cell(row, c++).Value = context.StaffName(item.AttendedBy);
            ws.Cell(row, c++).Value = context.Time(item.AttendedDate);
            ws.Cell(row, c++).Value = context.StaffName(item.CompletedBy);
            ws.Cell(row, c++).Value = context.Time(item.CompletedDate);
            ws.Cell(row, c++).Value = item.CancelledReason ?? "";
            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    private async Task<int> WriteSecondaryOutreachSheetAsync(XLWorkbook workbook, ExportContext context, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            .. OutreachHeaders(context, "Program"), "Registration Code", "Full Name", "Age", "Sex", "Status",
            .. AuditHeaders(context)
        ];

        var ws = CreateSheet(workbook, "Secondary Outreach", headers);
        var rows = await FilterSecondaryOutreach(context)
            .OrderByDescending(r => r.CreatedDate)
            .ToListAsync(cancellationToken);

        var row = 2;
        foreach (var item in rows)
        {
            var c = 1;
            WriteOutreachCells(ws, row, ref c, context, item.CareProgramId, nameAlways: true);
            ws.Cell(row, c++).Value = item.RegistrationCode ?? "";
            ws.Cell(row, c++).Value = item.FullName;
            ws.Cell(row, c++).Value = item.Age;
            ws.Cell(row, c++).Value = item.Sex;
            ws.Cell(row, c++).Value = item.Status;
            WriteAuditCells(ws, row, ref c, item, context);
            row++;
        }

        FinalizeSheet(ws, row - 1, headers.Length, context);
        return rows.Count;
    }

    /// <param name="otherwise">The single column other organizations have here, if any.</param>
    private static string[] OutreachHeaders(ExportContext context, string? otherwise = null)
        => context.ShowsLocation ? ["Programme", "Outreach", "Location"] : otherwise is null ? [] : [otherwise];

    private static void WriteOutreachCells(
        IXLWorksheet ws, int row, ref int column, ExportContext context, Guid? programId, bool nameAlways = false)
    {
        var program = programId is { } id ? context.Programs.GetValueOrDefault(id) : null;
        if (context.ShowsLocation)
        {
            ws.Cell(row, column++).Value = program is null ? "" : ProgrammeLabel(program.ProgramType);
            ws.Cell(row, column++).Value = program?.Name ?? "";
            ws.Cell(row, column++).Value = program?.TargetCommunity ?? "";
        }
        else if (nameAlways)
        {
            ws.Cell(row, column++).Value = program?.Name ?? "";
        }
    }

    private static string ProgrammeLabel(CareProgramType type) => type switch
    {
        CareProgramType.Primary => "Health-in-Motion (HIM)",
        CareProgramType.VisionFirstPlus => "Vision First Plus (VF+)",
        _ => "VF+ activity"
    };

    private static IXLWorksheet CreateSheet(XLWorkbook workbook, string name, IReadOnlyList<string> headers)
    {
        var ws = workbook.Worksheets.Add(name);
        for (var i = 0; i < headers.Count; i++)
        {
            ws.Cell(1, i + 1).Value = headers[i];
        }

        StyleHeaderRow(ws, 1, headers.Count);
        return ws;
    }

    private static void FinalizeSheet(IXLWorksheet ws, int lastDataRow, int columnCount, ExportContext context)
    {
        if (lastDataRow >= 1)
        {
            var tableRange = ws.Range(1, 1, Math.Max(lastDataRow, 1), columnCount);
            tableRange.SetAutoFilter();
            ws.SheetView.FreezeRows(1);

            if (lastDataRow >= 2)
            {
                for (var row = 2; row <= lastDataRow; row++)
                {
                    if (row % 2 == 0)
                    {
                        ws.Range(row, 1, row, columnCount).Style.Fill.BackgroundColor = XLColor.FromHtml(AccentColor);
                    }
                }
            }
        }

        foreach (var cell in ws.Range(1, 1, Math.Max(lastDataRow, 1), columnCount).CellsUsed(c => context.ShowsLocation && c.DataType == XLDataType.DateTime))
        {
            cell.Style.DateFormat.Format = "dd mmm yyyy hh:mm";
        }

        ws.Columns(1, columnCount).AdjustToContents(8, 48);
        ws.Row(1).Height = 22;
    }

    private static void StyleHeaderRow(IXLWorksheet ws, int row, int columnCount)
    {
        var range = ws.Range(row, 1, row, columnCount);
        range.Style.Fill.BackgroundColor = XLColor.FromHtml(HeaderColor);
        range.Style.Font.FontColor = XLColor.White;
        range.Style.Font.Bold = true;
        range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
    }

    /// <summary>MedReach names the data collector and gives Nigerian time; other organizations keep their columns.</summary>
    private static string[] AuditHeaders(ExportContext context) => context.ShowsLocation
        ? ["Data Collector", "Date And Time", "Last Changed By", "Last Changed", "Archived"]
        : ["Created By", "Created Date", "Updated By", "Updated Date", "Archived"];

    private static void WriteAuditCells(IXLWorksheet ws, int row, ref int column, AuditEntity entity, ExportContext context)
    {
        ws.Cell(row, column++).Value = context.StaffName(entity.CreatedBy);
        ws.Cell(row, column++).Value = context.Time(entity.CreatedDate);
        ws.Cell(row, column++).Value = context.StaffName(entity.UpdatedBy);
        ws.Cell(row, column++).Value = context.Time(entity.UpdatedDate);
        ws.Cell(row, column++).Value = entity.Archived ? "Yes" : "No";
    }

    private static void WriteSummarySheet(
        IXLWorksheet ws,
        ExportRecordsRequest request,
        string exportedBy,
        IReadOnlyList<ExportRecordModule> modules,
        ExportContext context)
    {
        ws.Cell(1, 1).Value = "MedReach Clinical Records Export";
        ws.Range(1, 1, 1, 3).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 16;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml(HeaderColor);

        ws.Cell(3, 1).Value = "Exported by";
        ws.Cell(3, 2).Value = context.StaffName(exportedBy);
        ws.Cell(4, 1).Value = context.ShowsLocation ? "Generated (Nigerian time)" : "Generated (UTC)";
        ws.Cell(4, 2).Value = context.Time(DateTime.UtcNow);
        ws.Cell(4, 2).Style.DateFormat.Format = "yyyy-mm-dd hh:mm";

        ws.Cell(6, 1).Value = "Date from";
        ws.Cell(6, 2).Value = request.FromDate;
        ws.Cell(7, 1).Value = "Date to";
        ws.Cell(7, 2).Value = request.ToDate;
        ws.Cell(8, 1).Value = "Include archived";
        ws.Cell(8, 2).Value = request.IncludeArchived ? "Yes" : "No";
        ws.Cell(9, 1).Value = "Patient filter";
        ws.Cell(9, 2).Value = string.IsNullOrWhiteSpace(request.ClientSearch) ? "All patients" : request.ClientSearch.Trim();
        ws.Cell(10, 1).Value = "Outreach filter";
        ws.Cell(10, 2).Value = FormatOutreachFilter(request, context.SelectedProgram, context.ShowsLocation);

        ws.Cell(12, 1).Value = "Modules";
        ws.Cell(12, 2).Value = string.Join(", ", modules.Select(m => ModuleCatalog.First(c => c.Module == m).Name));

        ws.Cell(14, 1).Value = "Module";
        ws.Cell(14, 2).Value = "Rows exported";
        StyleHeaderRow(ws, 14, 2);

        ws.Column(1).Width = 28;
        ws.Column(2).Width = 40;
    }

    private static string FormatOutreachFilter(ExportRecordsRequest request, CareProgram? selectedProgram, bool showsLocation)
        => request.OutreachScope switch
        {
            ExportOutreachScope.FacilityOnly => "Facility only (non-outreach patients)",
            ExportOutreachScope.CareProgram when selectedProgram != null =>
                $"{selectedProgram.Name} ({(showsLocation ? ProgrammeLabel(selectedProgram.ProgramType) : selectedProgram.ProgramType.ToString())}, {selectedProgram.Status})",
            ExportOutreachScope.CareProgram => "Specific outreach program (not found)",
            ExportOutreachScope.HealthInMotion => "All HIM outreaches",
            ExportOutreachScope.VisionFirstPlus => "All VF+ outreaches",
            _ => "All records"
        };

    private static void WriteSummaryCounts(IXLWorksheet ws, IReadOnlyList<ExportModuleCountDto> counts)
    {
        var row = 15;
        foreach (var item in counts)
        {
            ws.Cell(row, 1).Value = item.Name;
            ws.Cell(row, 2).Value = item.Count;
            row++;
        }

        ws.Cell(row + 1, 1).Value = "Total records";
        ws.Cell(row + 1, 1).Style.Font.Bold = true;
        ws.Cell(row + 1, 2).Value = counts.Sum(c => c.Count);
        ws.Cell(row + 1, 2).Style.Font.Bold = true;
    }

    private static string JoinList(IEnumerable<string> values)
        => string.Join("; ", values.Where(v => !string.IsNullOrWhiteSpace(v)));

    private static string FormatBool(bool? value)
        => value switch
        {
            true => "Yes",
            false => "No",
            _ => ""
        };

    private static string Slugify(string value)
    {
        var chars = value.Trim().ToLowerInvariant()
            .Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_')
            .ToArray();
        var slug = new string(chars);
        return string.IsNullOrWhiteSpace(slug) ? "medreach" : slug[..Math.Min(slug.Length, 24)];
    }

    private sealed class ExportContext(
        ExportRecordsRequest request,
        Dictionary<Guid, Patient> patients,
        List<Guid> patientIds,
        DateTime? toDate,
        CareProgram? selectedProgram,
        Dictionary<Guid, CareProgram> programs,
        bool showsLocation,
        Dictionary<string, string> staff)
    {
        /// <summary>The staff member's full name at MedReach, otherwise what the record holds.</summary>
        public string StaffName(string? recordedBy)
            => !ShowsLocation ? recordedBy ?? "" : StaffNames.Display(staff, recordedBy) ?? StaffNames.UserName(recordedBy) ?? "";

        public DateTime? Time(DateTime? utc) => ShowsLocation && utc is { } at ? NigeriaTime.From(at) : utc;

        /// <summary>First moment of the chosen period.</summary>
        public DateTime? FromDate { get; } = showsLocation && request.FromDate is { } day ? NigeriaTime.StartOfDayUtc(day) : request.FromDate;

        public ExportRecordsRequest Request { get; } = request;
        public Dictionary<Guid, Patient> Patients { get; } = patients;
        public List<Guid> PatientIds { get; } = patientIds;
        public DateTime? ToDate { get; } = toDate;
        public CareProgram? SelectedProgram { get; } = selectedProgram;
        public Dictionary<Guid, CareProgram> Programs { get; } = programs;

        /// <summary>MedReach reports by programme and location, so every sheet carries both.</summary>
        public bool ShowsLocation { get; } = showsLocation;
    }
}
