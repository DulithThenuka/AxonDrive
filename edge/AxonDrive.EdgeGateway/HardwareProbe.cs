using System.Diagnostics;

namespace AxonDrive.EdgeGateway;

internal sealed record HardwareProbeResult(
    DateTimeOffset CheckedAtUtc,
    string Port,
    int BaudRate,
    bool PortOpened,
    bool AdapterResponded,
    bool Elm327IdentityClaimed,
    string AdapterIdentity,
    long RoundTripMilliseconds,
    string Status,
    string? Error)
{
    public static HardwareProbeResult Failed(string port, int baudRate, string error) =>
        new(DateTimeOffset.UtcNow, port, baudRate, false, false, false, "Unknown", 0, "Connection failed", error);
}

internal static class HardwareProbe
{
    public static HardwareProbeResult Run(string portName, int baudRate)
    {
        if (string.IsNullOrWhiteSpace(portName)) throw new ArgumentException("A COM port is required.", nameof(portName));
        var timer = Stopwatch.StartNew();
        using var transport = new SerialElm327Transport(portName.Trim(), baudRate);
        string identity;
        try
        {
            _ = Clean(transport.Send("ATZ", TimeSpan.FromSeconds(8)));
            identity = Clean(transport.Send("ATI", TimeSpan.FromSeconds(5)));
        }
        catch (TimeoutException ex)
        {
            timer.Stop();
            return new HardwareProbeResult(DateTimeOffset.UtcNow, portName.Trim(), baudRate, true, false, false,
                "No adapter identity returned", timer.ElapsedMilliseconds, "Port opened; adapter did not complete the probe", ex.Message);
        }
        timer.Stop();

        var responded = !string.IsNullOrWhiteSpace(identity)
            && !identity.Contains("NO DATA", StringComparison.OrdinalIgnoreCase)
            && !identity.Contains("UNABLE TO CONNECT", StringComparison.OrdinalIgnoreCase)
            && !identity.Contains('?');
        var claimsElm = identity.Contains("ELM327", StringComparison.OrdinalIgnoreCase);
        var safeIdentity = string.IsNullOrWhiteSpace(identity) ? "No adapter identity returned" : identity;
        var status = !responded ? "Port opened; adapter response not verified" : claimsElm ? "ELM327 identity response received (not authenticity-verified)" : "Adapter responded; ELM327 compatibility requires further testing";
        return new HardwareProbeResult(DateTimeOffset.UtcNow, portName.Trim(), baudRate, true, responded, claimsElm,
            safeIdentity, timer.ElapsedMilliseconds, status, null);
    }

    private static string Clean(string value) => value.Replace(">", "", StringComparison.Ordinal).Trim();
}

internal static class HardwareEventLog
{
    private static readonly string PathName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AxonDrive", "EdgeGateway", "hardware-events.jsonl");

    public static void Append(HardwareProbeResult result)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.AppendAllText(PathName, System.Text.Json.JsonSerializer.Serialize(result,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) + Environment.NewLine);
    }
}
