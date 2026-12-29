using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Renaissance.Api.Authorization;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Persistence;

namespace Renaissance.Api.Controllers;

/// <summary>Lists the made-up patients and results so that they can be reviewed. It never changes anything.</summary>
[ApiController]
[Route("api/sample-records")]
[RequireModule(AppModule.Administration)]
public class SampleRecordsController(RenaissanceDbContext db) : ControllerBase
{
    /// <summary>What the demonstration seeders write in <see cref="AuditEntity.CreatedBy"/>.</summary>
    private static readonly string[] Markers = ["sample-seed", "demo-surveillance", "demo-clinical", NewSamplePatients.Marker];

    [HttpGet]
    public async Task<ActionResult<List<SampleRecordPatientDto>>> Get(CancellationToken cancellationToken)
    {
        var records = new List<(string Station, Guid PatientId, bool MadeUp, int Count)>();

        async Task CountAsync<T>(string station, IQueryable<T> set, System.Linq.Expressions.Expression<Func<T, Guid>> patientId)
            where T : AuditEntity
        {
            foreach (var madeUp in new[] { true, false })
            {
                var rows = await set.AsNoTracking()
                    .Where(x => madeUp == (x.CreatedBy != null && Markers.Contains(x.CreatedBy)))
                    .GroupBy(patientId)
                    .Select(g => new { g.Key, Count = g.Count() })
                    .ToListAsync(cancellationToken);
                records.AddRange(rows.Select(r => (station, r.Key, madeUp, r.Count)));
            }
        }

        await CountAsync("Triage", db.Triages, x => x.PatientId);
        await CountAsync("Consultations", db.Consultations, x => x.PatientId);
        await CountAsync("Laboratory", db.Laboratories, x => x.PatientId);
        await CountAsync("Pharmacy", db.PharmacyPrescriptions, x => x.PatientId);
        await CountAsync("Dental", db.DentalConsultations, x => x.PatientId);
        await CountAsync("Ancillary", db.Ancillaries, x => x.PatientId);
        await CountAsync("Optometrists", db.Optometrists, x => x.PatientId);
        await CountAsync("Ophthalmologists", db.Ophthalmologists, x => x.PatientId);
        await CountAsync("Cancer care, post eye surgery and ECG", db.ServiceRecords, x => x.PatientId);

        var withRecords = records.Where(r => r.MadeUp).Select(r => r.PatientId).Distinct().ToList();
        var patients = await db.Patients.AsNoTracking()
            .Where(p => (p.CreatedBy != null && Markers.Contains(p.CreatedBy)) || withRecords.Contains(p.Id))
            .OrderBy(p => p.ClientNumber)
            .Select(p => new { p.Id, p.ClientNumber, p.FullName, p.CreatedBy, p.Archived })
            .ToListAsync(cancellationToken);
        var byPatient = records.ToLookup(r => r.PatientId);

        return patients.Select(p =>
        {
            var madeUp = p.CreatedBy is not null && Markers.Contains(p.CreatedBy);
            return new SampleRecordPatientDto
            {
                PatientId = p.Id,
                PatientNumber = p.ClientNumber,
                FullName = madeUp ? p.FullName : null,
                IsMadeUp = madeUp,
                Archived = p.Archived,
                Records = byPatient[p.Id].Where(r => r.MadeUp).ToDictionary(r => r.Station, r => r.Count),
                StaffRecords = byPatient[p.Id].Where(r => !r.MadeUp).Sum(r => r.Count)
            };
        }).OrderBy(p => p.IsMadeUp).ThenBy(p => p.PatientNumber).ToList();
    }
}
