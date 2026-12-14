using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AxonDrive.EdgeService;

internal sealed class EdgeServiceConfiguration
{
    public int SchemaVersion { get; set; } = 1;
    public string ApiBaseUrl { get; set; } = "http://127.0.0.1:5080";
    public string? GatewayExecutablePath { get; set; }
    public int ManagementPort { get; set; } = 5190;
    public List<EdgeDeviceConfiguration> Devices { get; set; } = [];
}

internal sealed class EdgeDeviceConfiguration
{
    public Guid DeviceId { get; set; }
    public string DisplayName { get; set; } = "OBD Gateway";
    public string Port { get; set; } = "COM3";
    public int BaudRate { get; set; } = 38400;
    public int StatusPort { get; set; } = 5183;
    public int IntervalMs { get; set; } = 2000;
    public bool Enabled { get; set; } = true;
}

internal sealed class ConfigurationStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AxonDrive.EdgeService.Config.v1");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public static string DataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AxonDrive", "EdgeService");
    public static string ConfigPath => Path.Combine(DataRoot, "gateway-config.dpapi");

    public EdgeServiceConfiguration Load()
    {
        if (!File.Exists(ConfigPath))
            throw new FileNotFoundException($"Gateway configuration not found at {ConfigPath}. Run AxonDrive.EdgeService.exe --configure under the same Windows account used by the service.");
        var protectedBytes = File.ReadAllBytes(ConfigPath);
        var clear = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
        var config = JsonSerializer.Deserialize<EdgeServiceConfiguration>(clear, Json)
            ?? throw new InvalidDataException("Gateway configuration is empty or invalid.");
        Validate(config);
        return config;
    }

    public void Save(EdgeServiceConfiguration config)
    {
        Validate(config);
        Directory.CreateDirectory(DataRoot);
        var clear = JsonSerializer.SerializeToUtf8Bytes(config, Json);
        var protectedBytes = ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser);
        var temp = ConfigPath + ".tmp";
        var backup = ConfigPath + ".bak";
        File.WriteAllBytes(temp, protectedBytes);
        if (File.Exists(ConfigPath))
        {
            if (File.Exists(backup)) File.Delete(backup);
            File.Replace(temp, ConfigPath, backup, ignoreMetadataErrors: true);
        }
        else File.Move(temp, ConfigPath);
        CryptographicOperations.ZeroMemory(clear);
    }

    public static void Validate(EdgeServiceConfiguration config)
    {
        if (config.SchemaVersion != 1) throw new InvalidDataException("Unsupported Edge Service configuration schema.");
        if (config.Devices is null) throw new InvalidDataException("Device configuration list is missing.");
        if (!Uri.TryCreate(config.ApiBaseUrl, UriKind.Absolute, out var api) || !string.IsNullOrEmpty(api.UserInfo) ||
            (api.Scheme != Uri.UriSchemeHttps && !(api.Scheme == Uri.UriSchemeHttp && (api.IsLoopback || api.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)))))
            throw new InvalidDataException("API URL must use HTTPS, except for localhost development.");
        if (config.ManagementPort != 5190) throw new InvalidDataException("The local management API port is fixed at 5190 in this release.");
        if (config.Devices.Count > 20) throw new InvalidDataException("A maximum of 20 device agents is supported in this release.");
        var ids = new HashSet<Guid>();
        var ports = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var statusPorts = new HashSet<int> { config.ManagementPort };
        foreach (var device in config.Devices)
        {
            if (device is null) throw new InvalidDataException("Device configuration contains an empty entry.");
            if (device.DeviceId == Guid.Empty || !ids.Add(device.DeviceId)) throw new InvalidDataException("Every configured device must have a unique, valid device ID.");
            if (string.IsNullOrWhiteSpace(device.Port) || !Regex.IsMatch(device.Port, "^COM[1-9][0-9]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) throw new InvalidDataException($"Invalid COM port '{device.Port}'.");
            if (!ports.Add(device.Port)) throw new InvalidDataException($"COM port '{device.Port}' is assigned more than once.");
            if (device.BaudRate is < 1200 or > 921600) throw new InvalidDataException($"Invalid baud rate for {device.DisplayName}.");
            if (device.StatusPort is < 1024 or > 65535 || !statusPorts.Add(device.StatusPort)) throw new InvalidDataException($"Status port {device.StatusPort} is invalid or duplicated.");
            if (device.IntervalMs is < 1000 or > 60000) throw new InvalidDataException($"Polling interval for {device.DisplayName} must be 1000–60000 ms.");
            if (string.IsNullOrWhiteSpace(device.DisplayName) || device.DisplayName.Length > 80) throw new InvalidDataException("Device display name must contain 1–80 characters.");
        }
    }
}

internal static class ConfigurationWizard
{
    public static void Run()
    {
        var config = new EdgeServiceConfiguration();
        Console.WriteLine("AXONDRIVE EDGE SERVICE CONFIGURATION");
        Console.WriteLine("Configuration is encrypted with Windows DPAPI for the current Windows account.");
        Console.Write($"AxonDrive API URL [{config.ApiBaseUrl}]: ");
        var api = Console.ReadLine()?.Trim();
        if (!string.IsNullOrWhiteSpace(api)) config.ApiBaseUrl = api;
        Console.Write("Number of OBD gateway devices to manage (0-20) [0]: ");
        var countText = Console.ReadLine();
        var count = string.IsNullOrWhiteSpace(countText) ? 0 : int.TryParse(countText, out var parsed) ? parsed : -1;
        if (count is < 0 or > 20) throw new InvalidDataException("Device count must be between 0 and 20.");
        for (var i = 0; i < count; i++)
        {
            Console.WriteLine($"\nDEVICE {i + 1}");
            var idText = ReadRequired("Provisioned OBD Gateway device ID (GUID): ");
            if (!Guid.TryParse(idText, out var id) || id == Guid.Empty) throw new InvalidDataException("Device ID must be a valid GUID.");
            var name = ReadDefault("Display name", $"Vehicle gateway {i + 1}");
            var port = ReadDefault("Bluetooth SPP COM port", $"COM{3 + i}").ToUpperInvariant();
            var baud = ReadInt("Baud rate", 38400, 1200, 921600);
            var statusPort = ReadInt("Local health port", 5183 + i, 1024, 65535);
            var interval = ReadInt("Telemetry interval in milliseconds", 2000, 1000, 60000);
            config.Devices.Add(new EdgeDeviceConfiguration { DeviceId = id, DisplayName = name, Port = port, BaudRate = baud, StatusPort = statusPort, IntervalMs = interval, Enabled = true });
        }
        ConfigurationStore.Validate(config);
        new ConfigurationStore().Save(config);
        Console.WriteLine($"\nEncrypted configuration saved: {ConfigurationStore.ConfigPath}");
        Console.WriteLine("Pair each device with the Edge Gateway under this same Windows account before starting the service.");
    }

    private static string ReadRequired(string prompt)
    {
        Console.Write(prompt);
        return Console.ReadLine()?.Trim() ?? "";
    }
    private static string ReadDefault(string prompt, string value)
    {
        Console.Write($"{prompt} [{value}]: ");
        var result = Console.ReadLine()?.Trim();
        return string.IsNullOrWhiteSpace(result) ? value : result;
    }
    private static int ReadInt(string prompt, int fallback, int min, int max)
    {
        var text = ReadDefault(prompt, fallback.ToString());
        if (!int.TryParse(text, out var value) || value < min || value > max) throw new InvalidDataException($"{prompt} must be between {min} and {max}.");
        return value;
    }
}
