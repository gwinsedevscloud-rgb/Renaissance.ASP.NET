using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Common;

/// <summary>The service points a MedReach outreach works with, in the order patients move through them.</summary>
public static class ProgrammeFlow
{
    /// <summary>Every service point an outreach can be given.</summary>
    public static readonly AppModule[] All =
    [
        AppModule.Clients,
        AppModule.Triage,
        AppModule.Laboratory,
        AppModule.Consultations,
        AppModule.Ancillary,
        AppModule.CancerCare,
        AppModule.Dental,
        AppModule.Optometrists,
        AppModule.PostEyeSurgery,
        AppModule.Ecg,
        AppModule.Pharmacy
    ];

    private static readonly AppModule[] OnlyVisionFirstPlus = [AppModule.Ancillary, AppModule.CancerCare, AppModule.PostEyeSurgery];

    /// <summary>What a programme usually has: everything for VF+, fewer for HIM.</summary>
    public static AppModule[] Usual(CareProgramType type)
        => type == CareProgramType.VisionFirstPlus ? All : [.. All.Except(OnlyVisionFirstPlus)];

    public static AppModule[] For(CareProgram program) => For(program.ProgramType, program.ServicePoints);

    public static AppModule[] For(CareProgramType type, IReadOnlyCollection<string> chosen)
        => chosen.Count == 0
            ? Usual(type)
            : [.. All.Where(m => m == AppModule.Clients || chosen.Contains(m.ToString()))];

    /// <summary>The service points of the patient's outreach, or null when they do not limit where the patient may go.</summary>
    public static async Task<AppModule[]?> ForPatientAsync(IApplicationDbContext db, Guid patientId, CancellationToken cancellationToken)
    {
        var program = await db.Patients.AsNoTracking()
            .Where(p => p.Id == patientId && p.CareProgramId != null)
            .Join(db.CarePrograms.AsNoTracking(), p => p.CareProgramId, c => c.Id, (p, c) => c)
            .FirstOrDefaultAsync(cancellationToken);
        return program is { ServicePoints.Count: > 0 } ? For(program) : null;
    }

    /// <summary>Both eye queues are one service point.</summary>
    public static bool Has(AppModule[]? flow, AppModule module)
        => flow is null || flow.Contains(module == AppModule.Ophthalmologists ? AppModule.Optometrists : module);
}
