using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Options;

// Offline operation. Never replace the service's key directory or copy unrelated secrets.
public static class KeyRingExport
{
    public static void Run(string source, string destination, IConfiguration configuration)
    {
        if (!Path.IsPathFullyQualified(source) || !Directory.Exists(source)
            || !Path.IsPathFullyQualified(destination) || Path.Exists(destination))
            throw new InvalidOperationException("Choose an existing key ring and an unused absolute destination.");
        var target = configuration.GetSection("KeyExport");
        using var original = Provider(source, configuration);
        var keys = Read(original);
        if (keys.Count == 0) throw new InvalidOperationException("No keys found.");
        var stage = destination + "." + Guid.NewGuid().ToString("N");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(stage);
        else Directory.CreateDirectory(stage, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            using var output = Provider(stage, target);
            var encryptor = output.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlEncryptor
                as CertificateXmlEncryptor ?? throw new InvalidOperationException("Configure the destination certificate.");
            foreach (var file in Directory.EnumerateFiles(source, "*.xml"))
            {
                var xml = XElement.Load(file);
                if (xml.Name == "key")
                {
                    var id = Guid.Parse((string)xml.Attribute("id")!);
                    var descriptor = new XElement(keys[id]);
                    var secret = descriptor.Descendants().Single(e =>
                        (bool?)e.Attribute(XName.Get("requiresEncryption", "http://schemas.asp.net/2015/03/dataProtection")) == true);
                    var encrypted = encryptor.Encrypt(secret);
                    secret.ReplaceWith(new XElement(XName.Get("encryptedSecret", "http://schemas.asp.net/2015/03/dataProtection"),
                        new XAttribute("decryptorType", encrypted.DecryptorType.AssemblyQualifiedName!), encrypted.EncryptedElement));
                    xml.Element("descriptor")!.ReplaceNodes(descriptor);
                }
                else if (xml.Name != "revocation") throw new InvalidDataException("Unexpected key ring entry.");
                xml.Save(Path.Combine(stage, Path.GetFileName(file)));
            }
            var restored = Read(output);
            if (keys.Count != restored.Count || keys.Any(k => !XNode.DeepEquals(k.Value, restored[k.Key])))
                throw new InvalidDataException("Restored key ring differs.");
            Directory.Move(stage, destination);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    private static ServiceProvider Provider(string directory, IConfiguration configuration)
    {
        var services = new ServiceCollection();
        KeyProtection.Configure(services.AddDataProtection().PersistKeysToFileSystem(new(directory)), configuration);
        return services.BuildServiceProvider();
    }

    private static Dictionary<Guid, XElement> Read(IServiceProvider provider) =>
        provider.GetRequiredService<IKeyManager>().GetAllKeys()
            .ToDictionary(k => k.KeyId, k => k.Descriptor.ExportToXml().SerializedDescriptorElement);
}
