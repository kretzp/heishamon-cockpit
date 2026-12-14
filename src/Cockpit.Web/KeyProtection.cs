using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;

internal static class KeyProtection
{
    // Service-owned PEM files live outside the data directory and its backups.
    public static void Configure(IDataProtectionBuilder builder, IConfiguration? configuration)
    {
        if (configuration is null) return;
        var certificate = configuration["KeyProtection:CertificatePem"];
        var key = configuration["KeyProtection:PrivateKeyPem"];
        if (certificate is null && key is null) return;
        if (string.IsNullOrWhiteSpace(certificate) || string.IsNullOrWhiteSpace(key)
            || !Path.IsPathFullyQualified(certificate) || !Path.IsPathFullyQualified(key))
            throw new InvalidOperationException("Key protection requires absolute certificate and private key paths.");
        var cert = X509Certificate2.CreateFromPemFile(certificate, key);
        using var rsa = cert.GetRSAPrivateKey();
        if (rsa is null || rsa.KeySize < 2048)
            throw new InvalidOperationException("Key protection requires an RSA certificate of at least 2048 bits.");
        builder.ProtectKeysWithCertificate(cert).UnprotectKeysWithAnyCertificate(cert);
    }
}
