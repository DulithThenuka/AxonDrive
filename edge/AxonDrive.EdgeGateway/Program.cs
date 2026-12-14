using System.IO.Ports;
using System.Net.Http;
using System.Text.Json;
using AxonDrive.EdgeGateway;

var options = Options.Parse(args);
if (options.ListPorts)
{
    var ports = SerialPort.GetPortNames().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
    if (options.JsonOutput)
        Console.WriteLine(JsonSerializer.Serialize(new { scannedAtUtc = DateTimeOffset.UtcNow, ports }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
    else
        Console.WriteLine(ports.Length == 0 ? "No serial COM ports detected." : "Available serial ports (Bluetooth SPP adapters may appear here):\n" + string.Join(Environment.NewLine, ports));
    return;
}
if (!string.IsNullOrWhiteSpace(options.ProbePort))
{
    HardwareProbeResult result;
    try
    {
        result = HardwareProbe.Run(options.ProbePort!, options.BaudRate);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or ArgumentException or InvalidOperationException)
    {
        result = HardwareProbeResult.Failed(options.ProbePort!, options.BaudRate, ex.Message);
    }
    HardwareEventLog.Append(result);
    Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
    if (!result.AdapterResponded) Environment.ExitCode = 2;
    return;
}
if (options.SelfTest || options.Simulate)
{
    using var simulator = new SimulatedElm327Transport();
    var client = new Elm327Client(simulator);
    client.Initialize();
    var readings = client.ReadReadings();
    var confirmed = client.ReadDtcScan(pending: false);
    var pending = client.ReadDtcScan(pending: true);
    var snapshot = new EdgeSnapshot(DateTimeOffset.UtcNow, "simulator", client.AdapterId, client.Protocol, readings, confirmed.Codes, pending.Codes);
    Console.WriteLine(JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
    if (options.SelfTest)
    {
        if (!readings.Any(x => x.Pid == "010C" && Math.Abs(x.Value - 2000) < 0.01) ||
            !confirmed.Codes.Contains("P0118") || !pending.Codes.Contains("P0300"))
            throw new InvalidOperationException("Edge Gateway self-test failed.");
        Console.WriteLine("SELF-TEST PASSED: PID decoding and DTC decoding are working.");
    }
    return;
}
if (options.DeviceId is null)
    throw new ArgumentException("Specify --device-id GUID. Use --self-test before hardware is purchased.");
if (string.IsNullOrWhiteSpace(options.ApiBase)) throw new ArgumentException("API base URL is required.");

var store = new SecureStore();
var apiBase = options.ApiBase!;
if (options.Pair)
{
    Console.Write("One-time pairing code (input hidden): ");
    var pairingCode = ReadSecret();
    using var pairingApi = new AxonGatewayApi(apiBase);
    var pair = await pairingApi.PairAsync(options.DeviceId.Value, pairingCode, CancellationToken.None);
    if (!string.Equals(pair.Kind, "ObdGateway", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException($"The provisioned device kind is '{pair.Kind}', not 'ObdGateway'. Revoke it and provision an OBD Gateway device.");
    store.SaveToken(pair.DeviceId, pair.DeviceToken);
    store.SaveState(pair.DeviceId, new GatewayState(Math.Max(1, pair.NextSequence)));
    Console.WriteLine($"Paired securely. Device {pair.DeviceId:D}; token protected with Windows DPAPI for the current Windows user.");
    Console.WriteLine("The pairing code and device token were not written to the repository.");
    return;
}
if (string.IsNullOrWhiteSpace(options.Port))
    throw new ArgumentException("Specify --port COMx. Run with --list-ports to discover Bluetooth COM ports.");

var token = store.LoadToken(options.DeviceId.Value);
using var api = new AxonGatewayApi(apiBase, token);
using var transport = new SerialElm327Transport(options.Port!, options.BaudRate);
var elm = new Elm327Client(transport);
elm.Initialize();
Console.WriteLine($"Adapter: {elm.AdapterId}");
Console.WriteLine($"Vehicle protocol: {elm.Protocol}");
Console.WriteLine("Supported OBD-II PIDs discovered. Read-only monitoring started. Ctrl+C stops the gateway.");

using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
var queue = new OfflineQueue(store.QueuePath(options.DeviceId.Value));
var state = store.LoadState(options.DeviceId.Value, 1);
var nextSequence = Math.Max(1, state.NextSequence);
var nextDtcScan = DateTimeOffset.MinValue;
try
{
    while (!shutdown.IsCancellationRequested)
    {
        var cycleStarted = DateTimeOffset.UtcNow;
        var readings = elm.ReadReadings();
        if (readings.Count == 0) throw new InvalidOperationException("No supported live PID readings were returned by the vehicle ECU.");
        var confirmed = new DtcScanResult(false, Array.Empty<string>());
        var pending = new DtcScanResult(false, Array.Empty<string>());
        DiagnosticScanUpload? diagnosticUpload = null;
        if (cycleStarted >= nextDtcScan)
        {
            confirmed = elm.ReadDtcScan(pending: false);
            pending = elm.ReadDtcScan(pending: true);
            nextDtcScan = cycleStarted.AddSeconds(60);
            if (confirmed.Complete && pending.Complete)
                diagnosticUpload = new DiagnosticScanUpload(true, confirmed.Codes.ToArray(), pending.Codes.ToArray());
            Console.WriteLine($"DTC scan | complete: {confirmed.Complete && pending.Complete} | confirmed: {(confirmed.Codes.Count == 0 ? "none reported" : string.Join(", ", confirmed.Codes))} | pending: {(pending.Codes.Count == 0 ? "none reported" : string.Join(", ", pending.Codes))}");
        }

        double? Value(string pid) => readings.FirstOrDefault(x => x.Pid == pid)?.Value;
        var sample = new TelemetryUpload(nextSequence, Value("010D"), Value("010C"), Value("0105"), Value("0142"), diagnosticUpload);
        var localSnapshot = new EdgeSnapshot(DateTimeOffset.UtcNow, "physical-obd2", elm.AdapterId, elm.Protocol, readings, confirmed.Codes, pending.Codes);
        Console.WriteLine(JsonSerializer.Serialize(localSnapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        if (sample.SpeedKph is null && sample.EngineRpm is null && sample.CoolantCelsius is null && sample.BatteryVolts is null)
        {
            Console.WriteLine("No telemetry field accepted by the current AxonDrive gateway was available. Local PID readings were retained in the console only.");
            await Task.Delay(options.Interval, shutdown.Token);
            continue;
        }
        try
        {
            var flushed = await queue.FlushAsync(options.DeviceId.Value, api, shutdown.Token);
            if (flushed > 0) Console.WriteLine($"Offline queue replayed: {flushed} sample(s).");
            await api.SendSampleAsync(options.DeviceId.Value, sample, shutdown.Token);
            nextSequence++;
            store.SaveState(options.DeviceId.Value, new GatewayState(nextSequence));
            Console.WriteLine($"Accepted by AxonDrive API | sequence {sample.Sequence}");
        }
        catch (HttpRequestException ex) when (ex.StatusCode is not System.Net.HttpStatusCode.Unauthorized and not System.Net.HttpStatusCode.Forbidden and not System.Net.HttpStatusCode.Conflict)
        {
            queue.Enqueue(sample);
            nextSequence++;
            store.SaveState(options.DeviceId.Value, new GatewayState(nextSequence));
            Console.WriteLine($"API unavailable; sample {sample.Sequence} queued locally. Queue is bounded to 5,000 samples.");
        }
        await Task.Delay(options.Interval, shutdown.Token);
    }
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
Console.WriteLine("AxonDrive Edge Gateway stopped. Vehicle commands were never sent.");

static string ReadSecret()
{
    var chars = new List<char>();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); break; }
        if (key.Key == ConsoleKey.Backspace) { if (chars.Count > 0) chars.RemoveAt(chars.Count - 1); continue; }
        if (!char.IsControl(key.KeyChar)) chars.Add(key.KeyChar);
    }
    return new string(chars.ToArray());
}

internal sealed record Options(bool ListPorts, bool JsonOutput, string? ProbePort, bool SelfTest, bool Simulate, bool Pair, Guid? DeviceId, string? Port, string? ApiBase, int BaudRate, TimeSpan Interval)
{
    public static Options Parse(string[] args)
    {
        string? Get(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        bool Has(string name) => args.Contains(name, StringComparer.OrdinalIgnoreCase);
        Guid? id = Guid.TryParse(Get("--device-id"), out var parsed) ? parsed : null;
        var baud = int.TryParse(Get("--baud"), out var b) && b is >= 1200 and <= 921600 ? b : 38400;
        var intervalMs = int.TryParse(Get("--interval-ms"), out var ms) && ms is >= 1000 and <= 60000 ? ms : 2000;
        return new Options(Has("--list-ports"), Has("--json"), Get("--probe-port"), Has("--self-test"), Has("--simulate"), Has("--pair"), id,
            Get("--port"), Get("--api") ?? "http://127.0.0.1:5080", baud, TimeSpan.FromMilliseconds(intervalMs));
    }
}
