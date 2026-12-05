using Microsoft.AspNetCore.Components;

namespace MedReach.Field.Services;

public static class ModuleGate
{
    /// <summary>
    /// Redirects home when the signed-in user lacks every listed module.
    /// Returns true when access is allowed.
    /// </summary>
    public static bool AllowOrRedirect(AuthSessionService auth, NavigationManager nav, params string[] modules)
    {
        if (!auth.IsAuthenticated)
        {
            nav.NavigateTo("login");
            return false;
        }

        if (modules.Length == 0 || auth.HasAnyModule(modules))
        {
            return true;
        }

        nav.NavigateTo("");
        return false;
    }
}
