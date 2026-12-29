using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common.Interfaces;

namespace Renaissance.Infrastructure.Security;

/// <summary>
/// Signed with this server's own key together with the current password hash, so nothing is stored and the code stops
/// working as soon as the password changes.
/// </summary>
public class PasswordResetCodes(IOptions<JwtOptions> options) : IPasswordResetCodes
{
    public static readonly TimeSpan Life = TimeSpan.FromHours(1);

    public string Create(Guid userId, string passwordHash)
    {
        var until = DateTimeOffset.UtcNow.Add(Life).ToUnixTimeSeconds();
        return $"{userId:N}.{until}.{Sign(userId, until, passwordHash)}";
    }

    public Guid? ReadUserId(string? code)
        => Guid.TryParseExact(code?.Split('.')[0], "N", out var userId) ? userId : null;

    public bool IsValid(string? code, Guid userId, string passwordHash)
    {
        var parts = code?.Split('.') ?? [];
        return parts.Length == 3
            && ReadUserId(code) == userId
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var until)
            && until >= DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(parts[2]), Encoding.ASCII.GetBytes(Sign(userId, until, passwordHash)));
    }

    private string Sign(Guid userId, long until, string passwordHash)
        => Convert.ToHexStringLower(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(options.Value.Key),
            Encoding.UTF8.GetBytes($"password-reset|{userId:N}|{until}|{passwordHash}")));
}
