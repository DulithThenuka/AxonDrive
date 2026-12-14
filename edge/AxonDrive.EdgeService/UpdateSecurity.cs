using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AxonDrive.EdgeService;

internal sealed record EdgeUpdateManifest(string Version, string PackageFileName, string PackageSha256, string MinimumServiceVersion, string? ReleaseNotes = null);

internal static class UpdateSecurity
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AxonDrive.EdgeService.UpdateSigningKey.v1");
    private static string PrivateKeyPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AxonDrive", "EdgeService", "update-signing-key.dpapi");
    private static string PublicKeyPath => Path.Combine(ConfigurationStore.DataRoot, "update-public-key.pem");

    public static void GenerateKey()
    {
        if (File.Exists(PrivateKeyPath) || File.Exists(PublicKeyPath)) throw new InvalidOperationException("An update signing key already exists. Key rotation must be a separately reviewed operation.");
        using var rsa = RSA.Create(3072);
        var privateBytes = Encoding.UTF8.GetBytes(rsa.ExportPkcs8PrivateKeyPem());
        var protectedBytes = ProtectedData.Protect(privateBytes, Entropy, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(PrivateKeyPath)!);
        Directory.CreateDirectory(ConfigurationStore.DataRoot);
        File.WriteAllBytes(PrivateKeyPath, protectedBytes);
        File.WriteAllText(PublicKeyPath, rsa.ExportSubjectPublicKeyInfoPem(), new UTF8Encoding(false));
        CryptographicOperations.ZeroMemory(privateBytes);
        Console.WriteLine($"Update public key installed: {PublicKeyPath}");
        Console.WriteLine("Private signing key is DPAPI-protected for the current Windows user and is not stored in the repository.");
    }

    public static void SignManifest(string manifestPath)
    {
        if (!File.Exists(PrivateKeyPath)) throw new FileNotFoundException("Update signing key not found. Run --generate-update-key first.", PrivateKeyPath);
        var manifestBytes = File.ReadAllBytes(manifestPath);
        using var rsa = RSA.Create();
        var privateBytes = ProtectedData.Unprotect(File.ReadAllBytes(PrivateKeyPath), Entropy, DataProtectionScope.CurrentUser);
        try { rsa.ImportFromPem(Encoding.UTF8.GetString(privateBytes)); }
        finally { CryptographicOperations.ZeroMemory(privateBytes); }
        var signature = rsa.SignData(manifestBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        var signaturePath = manifestPath + ".sig";
        File.WriteAllText(signaturePath, Convert.ToBase64String(signature), new UTF8Encoding(false));
        Console.WriteLine($"Signed manifest: {signaturePath}");
    }

    public static EdgeUpdateManifest Verify(string manifestPath, string signaturePath, string packagePath)
    {
        if (!File.Exists(PublicKeyPath)) throw new FileNotFoundException("Trusted update public key is not installed. Install the Edge Service and generate its update key first.", PublicKeyPath);
        if (new FileInfo(manifestPath).Length > 64 * 1024) throw new InvalidDataException("Update manifest exceeds the 64 KiB limit.");
        if (new FileInfo(signaturePath).Length > 16 * 1024) throw new InvalidDataException("Update signature file exceeds the 16 KiB limit.");
        if (new FileInfo(packagePath).Length > 1024L * 1024 * 1024) throw new InvalidDataException("Update package exceeds the 1 GiB limit.");
        var manifestBytes = File.ReadAllBytes(manifestPath);
        var signature = Convert.FromBase64String(File.ReadAllText(signaturePath).Trim());
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(PublicKeyPath));
        if (!rsa.VerifyData(manifestBytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new CryptographicException("Update manifest signature is invalid.");
        var manifest = JsonSerializer.Deserialize<EdgeUpdateManifest>(manifestBytes, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Update manifest is empty.");
        if (string.IsNullOrWhiteSpace(manifest.Version) || string.IsNullOrWhiteSpace(manifest.MinimumServiceVersion) ||
            string.IsNullOrWhiteSpace(manifest.PackageFileName) || string.IsNullOrWhiteSpace(manifest.PackageSha256) ||
            !Version.TryParse(manifest.Version, out _) || !Version.TryParse(manifest.MinimumServiceVersion, out var minimumServiceVersion))
            throw new InvalidDataException("Update manifest contains missing or invalid required fields.");
        var currentServiceVersion = typeof(UpdateSecurity).Assembly.GetName().Version ?? new Version(1, 0, 0, 0);
        if (currentServiceVersion < minimumServiceVersion)
            throw new InvalidOperationException($"This update requires Edge Service {minimumServiceVersion} or newer; installed verifier is {currentServiceVersion}.");
        if (manifest.PackageSha256.Length != 64 || !manifest.PackageSha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("Manifest package SHA-256 must be 64 hexadecimal characters.");
        if (Path.GetFileName(manifest.PackageFileName) != manifest.PackageFileName || !string.Equals(Path.GetFileName(packagePath), manifest.PackageFileName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Package filename does not match the signed manifest.");
        using var packageStream = File.OpenRead(packagePath);
        var actualHash = Convert.ToHexString(SHA256.HashData(packageStream));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(actualHash), Encoding.ASCII.GetBytes(manifest.PackageSha256.ToUpperInvariant())))
            throw new CryptographicException("Update package SHA-256 does not match the signed manifest.");
        ValidateArchive(packagePath);
        return manifest;
    }

    private static void ValidateArchive(string packagePath)
    {
        using var archive = ZipFile.OpenRead(packagePath);
        if (archive.Entries.Count is 0 or > 10000) throw new InvalidDataException("Update archive entry count is invalid.");
        long totalUncompressed = 0;
        var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.StartsWith('/') || name.Contains(':') || name.Split('/').Any(part => part is ".." or "."))
                throw new InvalidDataException($"Unsafe update archive path: {entry.FullName}");
            if (!(name.StartsWith("EdgeGateway/", StringComparison.Ordinal) || name.StartsWith("EdgeService/", StringComparison.Ordinal)))
                throw new InvalidDataException($"Unexpected update archive root: {entry.FullName}");
            if (!seenPaths.Add(name)) throw new InvalidDataException($"Duplicate update archive path: {entry.FullName}");
            var unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixMode == 0xA000) throw new InvalidDataException("Symbolic links are not permitted in update packages.");
            totalUncompressed += entry.Length;
            if (totalUncompressed > 1024L * 1024 * 1024) throw new InvalidDataException("Update archive exceeds the 1 GiB uncompressed limit.");
            if (!entry.FullName.EndsWith('/')) required.Add(name);
        }
        if (!required.Contains("EdgeGateway/AxonDrive.EdgeGateway.exe") || !required.Contains("EdgeService/AxonDrive.EdgeService.exe"))
            throw new InvalidDataException("Update archive must contain both EdgeGateway and EdgeService executables.");
    }
}
