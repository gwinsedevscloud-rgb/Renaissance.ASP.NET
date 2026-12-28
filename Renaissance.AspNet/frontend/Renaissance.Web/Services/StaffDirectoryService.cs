using Renaissance.Application.Common;

namespace Renaissance.Web.Services;

/// <summary>Turns the username kept on a record into the staff member's name.</summary>
public sealed class StaffDirectoryService(RenaissanceApiClient api)
{
    private Task<Dictionary<string, string>>? _names;

    public async Task<string?> NameAsync(string? recordedBy)
    {
        if (StaffUserName(recordedBy) is not { } userName)
        {
            return null;
        }

        try
        {
            var names = await (_names ??= api.GetStaffNamesAsync());
            return names.GetValueOrDefault(userName) ?? userName;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            _names = null;
            return userName;
        }
    }

    /// <summary>Tablet records add "|field:device" after the username.</summary>
    private static string? StaffUserName(string? recordedBy)
    {
        var name = recordedBy?.Split('|')[0].Trim();
        return string.IsNullOrEmpty(name) || name == "system" ? null : name;
    }
}
