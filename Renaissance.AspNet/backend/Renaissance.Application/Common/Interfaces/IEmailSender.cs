namespace Renaissance.Application.Common.Interfaces;

public sealed record EmailMessage(string To, string ToName, string Subject, string Text, string Html);

public interface IEmailSender
{
    /// <summary>False until this server has been given an email account to send from.</summary>
    bool IsSetUp { get; }

    /// <summary>The web address people sign in at, without a slash at the end. Empty when it is not known.</summary>
    string SignInUrl { get; }

    /// <summary>Returns null when the message was handed over, or else why it could not be sent.</summary>
    Task<string?> SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

/// <summary>The code in a "choose a new password" link: works once, and only for a short time.</summary>
public interface IPasswordResetCodes
{
    string Create(Guid userId, string passwordHash);

    /// <summary>The person the code was made for, or null when it is not a code from this server.</summary>
    Guid? ReadUserId(string? code);
    bool IsValid(string? code, Guid userId, string passwordHash);
}
