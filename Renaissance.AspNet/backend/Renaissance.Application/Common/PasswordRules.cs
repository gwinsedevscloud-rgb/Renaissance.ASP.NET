using Renaissance.Domain.Entities;

namespace Renaissance.Application.Common;

/// <summary>The one place that says what a sign-in password must look like.</summary>
public static class PasswordRules
{
    public const int MinimumLength = 8;
    public const int WrongTriesAllowed = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    /// <summary>MedReach staff may go on working with the password they were given and are only reminded to choose their own.</summary>
    public static bool MustChangeFirst(AppUser user) => user.MustChangePassword && user.TenantId != Tenant.DefaultTenantId;

    // The starting passwords were "Role@123", so a common word with a few numbers or signs around it is refused.
    private static readonly HashSet<string> GuessableWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin", "administrator", "nurse", "clinician", "doctor", "pharmacist", "pharmacy", "lab", "laboratory",
        "dental", "eye", "eyecare", "stakeholder", "platform", "registration", "officer", "triage", "user", "staff",
        "password", "passw", "pass", "welcome", "changeme", "default", "test", "qwerty", "abc", "abcd", "abcdef",
        "letmein", "medreach", "renaissance", "ecews", "health", "hospital", "clinic", "outreach"
    };

    /// <summary>Why the password is not acceptable, or null when it is fine.</summary>
    public static string? Problem(string? password, string? userName)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinimumLength)
        {
            return $"The password must be at least {MinimumLength} characters.";
        }

        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            return "The password must have at least one letter and one number.";
        }

        var name = userName?.Trim() ?? string.Empty;
        if (name.Length >= 3 && password.Contains(name, StringComparison.OrdinalIgnoreCase))
        {
            return "The password must not contain the username.";
        }

        // "P@ssw0rd1" is still "password".
        var word = new string(password.Where(char.IsLetter).ToArray());
        var spelled = new string(password.ToLowerInvariant()
            .Replace('@', 'a').Replace('0', 'o').Replace('$', 's').Replace('3', 'e')
            .Where(char.IsLetter).ToArray());
        return GuessableWords.Contains(word) || GuessableWords.Contains(spelled)
            ? "That password is too easy to guess. Use a few words or something only you would know."
            : null;
    }

    public static void Validate(string? password, string? userName)
    {
        if (Problem(password, userName) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }
    }
}
