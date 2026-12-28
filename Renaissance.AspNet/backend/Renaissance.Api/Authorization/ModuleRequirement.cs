using Microsoft.AspNetCore.Authorization;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Authorization;

public sealed class ModuleRequirement : IAuthorizationRequirement
{
    public ModuleRequirement(params AppModule[] anyOf)
    {
        AnyOf = anyOf;
    }

    /// <summary>One of these is enough.</summary>
    public IReadOnlyList<AppModule> AnyOf { get; }
}
