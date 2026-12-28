namespace Renaissance.Application.Common.Interfaces;

public interface ITenantContext
{
    /// <summary>Current organization id from the JWT. Null for platform super-admins.</summary>
    Guid? TenantId { get; }

    bool IsPlatformAdmin { get; }

    /// <summary>Signed-in username, recorded on everything that person does.</summary>
    string? UserName { get; }

    /// <summary>
    /// True while serving a web request: data is then limited to <see cref="TenantId"/>.
    /// False for startup migration and seeding, which work across organizations.
    /// </summary>
    bool IsolationRequired { get; }

    /// <summary>True when the signed-in user is limited to the outreaches they belong to.</summary>
    bool OutreachRestricted { get; }

    /// <summary>Outreaches the restricted user was added to.</summary>
    IReadOnlyList<Guid> AssignedProgramIds { get; }

    /// <summary>Outreaches whose patients the restricted user may see.</summary>
    IReadOnlyList<Guid> VisibleProgramIds { get; }

    /// <summary>
    /// The other HIM and VF+ outreaches, while the user works on one of them.
    /// Their patients and queues are left out. Empty when no programme was chosen.
    /// </summary>
    IReadOnlyList<Guid> OtherProgrammeIds { get; }

    /// <summary>Tenant id that data queries must use. Throws if platform admin has not selected a tenant.</summary>
    Guid RequireTenantId();
}
