using System.Security.Cryptography;
using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.DataProtection;

namespace ControlOperativo.Web.Services;

public sealed class DataProtectionPosDescuentoTokenProtector(IDataProtectionProvider provider)
    : IPosDescuentoTokenProtector
{
    private readonly ITimeLimitedDataProtector _protector =
        provider.CreateProtector("ControlOperativo.PosDescuento.v1").ToTimeLimitedDataProtector();

    public string Protect(string payload, TimeSpan lifetime)
        => _protector.Protect(payload, lifetime);

    public bool TryUnprotect(string token, out string payload)
    {
        payload = "";
        if (string.IsNullOrWhiteSpace(token)) return false;
        try
        {
            payload = _protector.Unprotect(token);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
