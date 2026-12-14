using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

// Kestrel checks the certificate chain during the direct TLS handshake.
// The account binding below is an additional check, never a replacement for the password.
public sealed class ClientCertificatePolicy
{
    private readonly Dictionary<string, string> pins = new(StringComparer.Ordinal);

    public ClientCertificatePolicy(IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>("Access:RequireClientCertificate")) return;
        if (!configuration.GetValue<bool>("Access:LocalHttps") || !configuration.GetValue("Access:RequireLogin", true))
            throw new InvalidOperationException("Client certificates require direct HTTPS and login.");
        foreach (var binding in configuration.GetSection("Access:ClientCertificatePins").GetChildren())
        {
            if (binding.Value is not { Length: 64 } pin || !pin.All(Uri.IsHexDigit))
                throw new InvalidOperationException("Expected SHA-256 client certificate fingerprints.");
            pins.Add(binding.Key, pin);
        }
        if (pins.Count == 0) throw new InvalidOperationException("At least one account binding is required.");
    }

    public bool Allows(string? account, X509Certificate2? certificate) =>
        pins.Count == 0 || (account is not null && certificate is not null &&
            pins.TryGetValue(account, out var expected) &&
            expected.Equals(certificate.GetCertHashString(HashAlgorithmName.SHA256), StringComparison.OrdinalIgnoreCase));
}
