using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Common;

public static class UserModuleResolver
{
    public static List<AppModule> Resolve(AppUser user)
    {
        if (user.Role?.IsSystem == true
            || string.Equals(user.Role?.Name, "Administrator", StringComparison.OrdinalIgnoreCase))
        {
            return AppModuleCatalog.All.ToList();
        }

        if (user.ModuleAccess.Count > 0)
        {
            return user.ModuleAccess.Select(m => m.Module).Distinct().OrderBy(m => m).ToList();
        }

        return user.Role?.ModuleAccess.Select(m => m.Module).Distinct().OrderBy(m => m).ToList() ?? [];
    }

    /// <summary>True for roles such as M&amp;E that come with Administration without being a full administrator.</summary>
    private static bool GrantsAdministration(AppRole role)
        => role.ModuleAccess.Any(m => m.Module == AppModule.Administration);

    public static void ApplyModules(AppUser user, IEnumerable<AppModule> modules, AppRole role)
    {
        var selected = modules.Distinct().ToHashSet();
        if (role.IsSystem)
        {
            selected = AppModuleCatalog.All.ToHashSet();
        }
        else if (!GrantsAdministration(role))
        {
            selected.Remove(AppModule.Administration);
        }

        user.ModuleAccess.Clear();
        foreach (var module in selected.OrderBy(m => m))
        {
            user.ModuleAccess.Add(new UserModuleAccess { UserId = user.Id, Module = module });
        }
    }

    public static void ValidateModules(IEnumerable<AppModule> modules, AppRole role)
    {
        var selected = modules.Distinct().ToList();
        if (role.IsSystem)
        {
            return;
        }

        if (selected.Count == 0)
        {
            throw new InvalidOperationException("Select at least one module for this user.");
        }

        if (selected.Contains(AppModule.Administration) && !GrantsAdministration(role))
        {
            throw new InvalidOperationException("This role does not include the Administration module. Choose a role that does, such as M&E.");
        }
    }
}
