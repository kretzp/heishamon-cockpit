using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;
using Cockpit.Infrastructure;
using Cockpit.Domain;
using Xunit;

namespace Cockpit.Integration;

public class BrokerBoundaryTests
{
    [Fact]
    public void ClientCertificateSecondFactorFailsClosedForMissingOrWrongAccount()
    {
        var config = new ConfigurationManager {
            ["Access:RequireClientCertificate"] = "true", ["Access:LocalHttps"] = "true" };
        Assert.Throws<InvalidOperationException>(() => new ClientCertificatePolicy(config));
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Fixture", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        config["Access:ClientCertificatePins:operator"] = cert.GetCertHashString(HashAlgorithmName.SHA256);
        var policy = new ClientCertificatePolicy(config);
        Assert.False(policy.Allows("operator", null));
        Assert.False(policy.Allows("admin", cert));
        Assert.True(policy.Allows("operator", cert));
    }

    [Fact]
    public void ProtectedKeyRingCanBeReopenedWithExternalCertificate()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=Fixture", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            var certificate = Path.Combine(dir.FullName, "cert.pem");
            var key = Path.Combine(dir.FullName, "key.pem");
            File.WriteAllText(certificate, cert.ExportCertificatePem());
            File.WriteAllText(key, rsa.ExportPkcs8PrivateKeyPem());
            var configuration = new ConfigurationManager {
                ["KeyProtection:CertificatePem"] = certificate, ["KeyProtection:PrivateKeyPem"] = key };
            var path = Path.Combine(dir.FullName, "protected");
            var store = new MqttSettingsStore(path, new(), configuration);
            store.Save(new("broker.invalid", 8883, "example", true, "replace", "fixture", "test-only", 0));
            Assert.Contains("encryptedSecret", File.ReadAllText(Directory.GetFiles(path, "key-*.xml").Single()));
            Assert.True(new MqttSettingsStore(path, new(), configuration).Read().Options.Username == "fixture");
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void OfflineMigrationAndRotationRestoreTheOriginalPayload()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var config = new ConfigurationManager();
            var source = Path.Combine(dir.FullName, "initial");
            new MqttSettingsStore(source, new()).Save(new("broker.invalid", 8883, "example", true, "replace", "fixture", "test-only", 0));
            foreach (var name in new[] { "first", "rotated" })
            {
                using var rsa = RSA.Create(2048);
                var request = new CertificateRequest($"CN={name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
                var dest = Path.Combine(dir.FullName, name);
                File.WriteAllText(dest + ".crt", cert.ExportCertificatePem());
                File.WriteAllText(dest + ".pem", rsa.ExportPkcs8PrivateKeyPem());
                config["KeyExport:KeyProtection:CertificatePem"] = dest + ".crt";
                config["KeyExport:KeyProtection:PrivateKeyPem"] = dest + ".pem";
                KeyRingExport.Run(source, dest, config);
                Assert.Throws<InvalidOperationException>(() => KeyRingExport.Run(source, dest, config));
                File.Copy(Path.Combine(source, "mqtt.protected"), Path.Combine(dest, "mqtt.protected"));
                config["KeyProtection:CertificatePem"] = dest + ".crt";
                config["KeyProtection:PrivateKeyPem"] = dest + ".pem";
                Assert.Equal("fixture", new MqttSettingsStore(dest, new(), config).Read().Options.Username);
                source = dest;
            }
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("other.invalid", 8883, true)]
    [InlineData("broker.invalid", 8884, true)]
    [InlineData("broker.invalid", 8883, false)]
    public void StoredCredentialsStayWithTheirBroker(string host, int port, bool tls)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new MqttSettingsStore(dir.FullName, new MqttReadOptions {
                Host = "broker.invalid", Port = 8883, UseTls = true, LiveReadOnly = true,
                Username = "fixture", Password = "test-only" });
            var initial = store.Read();
            var change = new MqttSettingsInput(host, port, "example", tls, "keep", null, null, initial.Revision);
            Assert.Throws<CommandRejected>(() => store.Save(change));
            Assert.Equal(initial, store.Read());
            var prefixOnly = store.Save(change with { Host = "broker.invalid", Port = 8883, UseTls = true });
            Assert.Equal("fixture", prefixOnly.Options.Username);
            Assert.Null(store.Save(change with { CredentialAction = "clear", Revision = prefixOnly.Revision }).Options.Password);
        }
        finally { dir.Delete(true); }
    }
}
