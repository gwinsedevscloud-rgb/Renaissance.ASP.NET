using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Renaissance.Web.Models;

namespace Renaissance.Web.Services;

public class AuthStateService
{
    public const string TokenStorageKey = "renaissance.auth.token";

    private const string ReminderKey = "renaissance.auth.password-later";

    /// <summary>A closed password reminder comes back after this long, and at every sign-in.</summary>
    public static readonly TimeSpan ReminderPause = TimeSpan.FromHours(1);

    private readonly ProtectedSessionStorage _session;

    public AuthStateService(ProtectedSessionStorage session)
    {
        _session = session;
    }

    public bool IsReady { get; private set; }
    public string? Token { get; private set; }
    public CurrentUserDto? User { get; private set; }
    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(Token) && User is not null;

    public event Action? Changed;

    public bool HasModule(AppModule module)
    {
        if (User is null)
        {
            return false;
        }

        // Only modules returned at login (role + hospital-enabled grants).
        return User.Modules.Contains(module);
    }

    public bool IsPlatformAdmin => User?.IsPlatformAdmin == true;

    public async Task<string?> ReadStoredTokenAsync()
    {
        try
        {
            var result = await _session.GetAsync<string>(TokenStorageKey);
            return result.Success ? result.Value : null;
        }
        catch
        {
            return null;
        }
    }

    public async Task SignInAsync(string token, CurrentUserDto user)
    {
        Token = token;
        User = user;
        IsReady = true;
        await _session.SetAsync(TokenStorageKey, token);
        await _session.DeleteAsync(ReminderKey);
        Changed?.Invoke();
    }

    public async Task<DateTime?> ReminderClosedAtAsync()
    {
        try
        {
            var result = await _session.GetAsync<DateTime>(ReminderKey);
            return result.Success ? result.Value : null;
        }
        catch
        {
            return null;
        }
    }

    public async Task CloseReminderAsync() => await _session.SetAsync(ReminderKey, DateTime.UtcNow);

    public void SetSession(string token, CurrentUserDto? user)
    {
        Token = token;
        User = user;
        IsReady = true;
        Changed?.Invoke();
    }

    public void MarkReady()
    {
        IsReady = true;
        Changed?.Invoke();
    }

    public async Task SignOutAsync()
    {
        Token = null;
        User = null;
        IsReady = true;
        try
        {
            await _session.DeleteAsync(TokenStorageKey);
        }
        catch
        {
            // Ignore storage failures on logout.
        }

        Changed?.Invoke();
    }
}
