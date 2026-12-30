namespace Renaissance.Application.Common.Interfaces;

/// <summary>Encrypts something this computer must remember, so that only this Windows account can read it again.</summary>
public interface ISecretProtector
{
    string Protect(string secret);

    /// <summary>Null when it was encrypted by another account or computer.</summary>
    string? Unprotect(string value);
}
