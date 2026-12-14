using Microsoft.AspNetCore.DataProtection;

namespace Server.Api.Modules.Auth;

public interface ITotpSecretProtector
{
    string Protect(string plaintextSecret);

    string Unprotect(string protectedSecret);
}

public sealed class TotpSecretProtector : ITotpSecretProtector
{
    private const string Purpose = "Cakra.Billing.Auth.TotpSecret.v1";
    private readonly IDataProtector protector;

    public TotpSecretProtector(IDataProtectionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        protector = provider.CreateProtector(Purpose);
    }

    public string Protect(string plaintextSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plaintextSecret);
        return protector.Protect(plaintextSecret);
    }

    public string Unprotect(string protectedSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(protectedSecret);
        return protector.Unprotect(protectedSecret);
    }
}
