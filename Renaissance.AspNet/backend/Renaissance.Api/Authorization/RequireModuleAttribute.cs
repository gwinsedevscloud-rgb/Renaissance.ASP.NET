using Renaissance.Domain.Enums;

namespace Renaissance.Api.Authorization;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireModuleAttribute : Microsoft.AspNetCore.Authorization.AuthorizeAttribute
{
    public RequireModuleAttribute(AppModule module)
        : base($"Module:{module}")
    {
    }
}

/// <summary>Any one of these modules is enough.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireAnyModuleAttribute : Microsoft.AspNetCore.Authorization.AuthorizeAttribute
{
    public const string PolicyPrefix = "AnyModule:";

    public RequireAnyModuleAttribute(params AppModule[] modules)
        : base(PolicyPrefix + string.Join(',', modules))
    {
    }
}

/// <summary>For patient lookups shared by every service point: any role that works with patients may use them.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequirePatientAccessAttribute : Microsoft.AspNetCore.Authorization.AuthorizeAttribute
{
    public const string PolicyName = "PatientAccess";

    public static readonly AppModule[] Modules =
    [
        AppModule.Clients, AppModule.Triage, AppModule.Consultations, AppModule.Pharmacy, AppModule.Laboratory,
        AppModule.Dental, AppModule.Ancillary, AppModule.Optometrists, AppModule.Ophthalmologists,
        AppModule.CancerCare, AppModule.PostEyeSurgery, AppModule.Ecg, AppModule.SecondaryOutreach, AppModule.ClientDashboard
    ];

    public RequirePatientAccessAttribute()
        : base(PolicyName)
    {
    }
}
