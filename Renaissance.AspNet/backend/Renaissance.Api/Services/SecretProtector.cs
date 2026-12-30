using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Renaissance.Application.Common.Interfaces;

namespace Renaissance.Api.Services;

public class SecretProtector(IDataProtectionProvider protection) : ISecretProtector
{
    private readonly IDataProtector _protector = protection.CreateProtector("MedReach.CloudConnection");

    public string Protect(string secret) => _protector.Protect(secret);

    public string? Unprotect(string value)
    {
        try
        {
            return _protector.Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
