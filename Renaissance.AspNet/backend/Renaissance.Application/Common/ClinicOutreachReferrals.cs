using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Common;

public static class ClinicOutreachReferrals
{
    /// <summary>
    /// The referrals that belong to a clinic outreach (dental, eye): sent to its module from the day it started.
    /// While it is still active, referrals made after the planned end date count too, because the team is still working.
    /// </summary>
    public static IQueryable<Referral> ForClinicOutreach(this IQueryable<Referral> referrals, CareProgram program)
    {
        var module = program.LinkedClinicalModule;
        var from = program.StartDate.Date;
        var to = program.Status == CareProgramStatus.Active ? DateTime.MaxValue : program.EndDate.Date.AddDays(1);

        return referrals.Where(r => !r.Archived
            && r.TargetModule == module
            && r.Status != ReferralStatus.Cancelled
            && r.CreatedDate >= from
            && r.CreatedDate < to);
    }
}
