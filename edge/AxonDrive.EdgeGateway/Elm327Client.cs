using System.Globalization;
using System.Text.RegularExpressions;

namespace AxonDrive.EdgeGateway;

internal sealed class Elm327Client(IElm327Transport transport)
{
    private readonly Dictionary<int, uint> _pidBlocks = [];
    public string AdapterId { get; private set; } = "Unknown ELM327 adapter";
    public string Protocol { get; private set; } = "Unknown";

    public void Initialize()
    {
        AdapterId = Clean(transport.Send("ATZ", TimeSpan.FromSeconds(8))).Trim();
        if (string.IsNullOrWhiteSpace(AdapterId)) AdapterId = "ELM327-compatible adapter (identity unavailable)";
        SendSetup("ATE0");
        SendSetup("ATL0");
        SendSetup("ATS0");
        SendSetup("ATH0");
        SendSetup("ATSP0");
        Protocol = Clean(transport.Send("ATDP", TimeSpan.FromSeconds(5))).Trim();
        if (string.IsNullOrWhiteSpace(Protocol)) Protocol = "Automatic protocol selection";
        DiscoverSupportedPids();
    }

    private void SendSetup(string command)
    {
        var response = Clean(transport.Send(command, TimeSpan.FromSeconds(4)));
        if (response.Contains('?')) throw new InvalidOperationException($"Adapter rejected required setup command {command}.");
    }

    private void DiscoverSupportedPids()
    {
        _pidBlocks.Clear();
        ReadSupportBlock(0x00);
        if (Supports(0x20)) ReadSupportBlock(0x20);
        if (Supports(0x40)) ReadSupportBlock(0x40);
        if (Supports(0x60)) ReadSupportBlock(0x60);
        if (_pidBlocks.Count == 0) throw new InvalidOperationException("The vehicle did not return a valid OBD-II PID support bitmap for 0100.");
    }

    private void ReadSupportBlock(int basePid)
    {
        var command = $"01{basePid:X2}";
        var response = transport.Send(command, TimeSpan.FromSeconds(20));
        var payload = FindPayload(response, 0x41, basePid);
        if (payload is null || payload.Length < 8) return;
        if (uint.TryParse(payload[..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bitmap))
            _pidBlocks[basePid] = bitmap;
    }

    private bool Supports(int pid)
    {
        var basePid = ((pid - 1) / 32) * 32;
        if (!_pidBlocks.TryGetValue(basePid, out var bitmap)) return false;
        var offset = pid - basePid;
        return offset is >= 1 and <= 32 && (bitmap & (1u << (32 - offset))) != 0;
    }

    public IReadOnlyList<PidReading> ReadReadings()
    {
        var readings = new List<PidReading>();
        foreach (var pid in new[] { 0x04, 0x05, 0x0C, 0x0D, 0x0F, 0x10, 0x11, 0x42 })
        {
            if (!Supports(pid)) continue;
            var response = transport.Send($"01{pid:X2}", TimeSpan.FromSeconds(6));
            var payload = FindPayload(response, 0x41, pid);
            if (payload is null || payload.Length < 2) continue;
            if (TryDecode(pid, payload, out var reading)) readings.Add(reading);
        }
        return readings;
    }

    public DtcScanResult ReadDtcScan(bool pending)
    {
        var service = pending ? "47" : "43";
        var response = transport.Send(pending ? "07" : "03", TimeSpan.FromSeconds(12));
        var compact = Compact(response);
        var index = compact.IndexOf(service, StringComparison.Ordinal);
        if (index < 0) return new DtcScanResult(false, Array.Empty<string>());
        var hex = compact[(index + 2)..];
        if (hex.Length % 4 != 0) return new DtcScanResult(false, Array.Empty<string>());
        var result = new List<string>();
        for (var i = 0; i + 3 < hex.Length; i += 4)
        {
            var code = DtcDecoder.Decode(hex.Substring(i, 4));
            if (code is not null) result.Add(code);
        }
        return new DtcScanResult(true, result.Distinct(StringComparer.Ordinal).Take(32).ToArray());
    }

    private static bool TryDecode(int pid, string payload, out PidReading reading)
    {
        reading = default!;
        if (!TryByte(payload, 0, out var a)) return false;
        var needsTwoBytes = pid is 0x0C or 0x10 or 0x42;
        if (needsTwoBytes && !TryByte(payload, 2, out _)) return false;
        TryByte(payload, 2, out var b);
        var name = "Unknown";
        var unit = "";
        double value;
        switch (pid)
        {
            case 0x04: name = "Calculated engine load"; unit = "%"; value = a * 100.0 / 255.0; break;
            case 0x05: name = "Engine coolant temperature"; unit = "°C"; value = a - 40; break;
            case 0x0C: name = "Engine RPM"; unit = "rpm"; value = ((a * 256.0) + b) / 4.0; break;
            case 0x0D: name = "Vehicle speed"; unit = "km/h"; value = a; break;
            case 0x0F: name = "Intake air temperature"; unit = "°C"; value = a - 40; break;
            case 0x10: name = "Mass air flow"; unit = "g/s"; value = ((a * 256.0) + b) / 100.0; break;
            case 0x11: name = "Throttle position"; unit = "%"; value = a * 100.0 / 255.0; break;
            case 0x42: name = "Control module voltage"; unit = "V"; value = ((a * 256.0) + b) / 1000.0; break;
            default: return false;
        }
        reading = new PidReading($"01{pid:X2}", name, Math.Round(value, 2), unit, payload);
        return double.IsFinite(value);
    }

    private static bool TryByte(string payload, int offset, out int value)
    {
        value = 0;
        return payload.Length >= offset + 2 && int.TryParse(payload.Substring(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    private static string? FindPayload(string response, int service, int pid)
    {
        var prefix = $"{service:X2}{pid:X2}";
        foreach (var line in response.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var compact = Regex.Replace(line.ToUpperInvariant(), "[^0-9A-F]", "");
            var index = compact.IndexOf(prefix, StringComparison.Ordinal);
            if (index >= 0 && compact.Length >= index + prefix.Length + 2)
                return compact[(index + prefix.Length)..];
        }
        return null;
    }

    private static string Compact(string value) => Regex.Replace(value.ToUpperInvariant(), "[^0-9A-F]", "");
    private static string Clean(string value) => value.Replace(">", "", StringComparison.Ordinal).Trim();
}

internal static class DtcDecoder
{
    public static string? Decode(string bytes)
    {
        if (bytes.Length != 4 || bytes == "0000") return null;
        if (!byte.TryParse(bytes[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var first) ||
            !byte.TryParse(bytes[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var second)) return null;
        var family = (first >> 6) switch { 0 => 'P', 1 => 'C', 2 => 'B', _ => 'U' };
        var digit1 = (first >> 4) & 0x03;
        var digit2 = first & 0x0F;
        var digit3 = second >> 4;
        var digit4 = second & 0x0F;
        return $"{family}{digit1}{digit2:X1}{digit3:X1}{digit4:X1}";
    }
}
