using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common.Interfaces;

namespace Renaissance.Application.Common;

/// <summary>Turns the username stored on a record into the staff member's name.</summary>
public static class StaffNames
{
    /// <summary>Username from a record's CreatedBy. Tablet records add "|field:device" after it.</summary>
    public static string? UserName(string? recordedBy)
    {
        var name = recordedBy?.Split('|')[0].Trim();
        return string.IsNullOrEmpty(name) || name == "system" ? null : name;
    }

    public static async Task<Dictionary<string, string>> LoadAsync(
        IApplicationDbContext db, Guid tenantId, CancellationToken cancellationToken)
    {
        var users = await db.Users.AsNoTracking()
            .Where(u => u.TenantId == tenantId)
            .OrderBy(u => u.Archived)
            .Select(u => new { u.UserName, u.FullName })
            .ToListAsync(cancellationToken);

        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in users)
        {
            names.TryAdd(user.UserName, string.IsNullOrWhiteSpace(user.FullName) ? user.UserName : user.FullName);
        }

        return names;
    }

    /// <summary>Null when the record was not made by one of this organization's staff.</summary>
    public static string? Display(IReadOnlyDictionary<string, string> names, string? recordedBy)
        => UserName(recordedBy) is { } userName ? names.GetValueOrDefault(userName) : null;
}