using System.IO.Ports;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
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
if (options.HealthSelfTest)
{
    var health = new GatewayHealthMonitor();
    health.Connecting("COM_TEST", false);
    health.Connected("COM_TEST", "ELM327 simulator", "Self-test identity");
    health.RecordRead(120);
    health.RecordApiSuccess();
    var healthy = health.Snapshot();
    if (healthy.State != "Healthy" || healthy.LastCycleLatencyMs != 120 || healthy.LastApiSuccessUtc is null)
        throw new InvalidOperationException("Gateway health success test failed.");
    using var healthSelfTestServer = new LocalHealthServer(health, options.StatusPort);
    using var healthClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    await Task.Delay(100);
    using (var healthDocument = JsonDocument.Parse(await healthClient.GetStringAsync($"http://127.0.0.1:{options.StatusPort}/health")))
    {
        if (healthDocument.RootElement.GetProperty("state").GetString() != "Healthy")
            throw new InvalidOperationException("Local health API returned an unexpected state.");
    }
    using (var eventsDocument = JsonDocument.Parse(await healthClient.GetStringAsync($"http://127.0.0.1:{options.StatusPort}/events")))
    {
        if (eventsDocument.RootElement.ValueKind != JsonValueKind.Array || eventsDocument.RootElement.GetArrayLength() == 0)
            throw new InvalidOperationException("Local health events API returned no events.");
    }
    Console.WriteLine("LOCAL HEALTH API SELF-TEST PASSED: loopback /health and /events endpoints.");
    health.RecordConnectionFailure(new TimeoutException("Synthetic timeout test"));
    var degraded = health.Snapshot();
    if (degraded.TimeoutCount != 1 || degraded.State != "Degraded")
        throw new InvalidOperationException("Gateway timeout monitoring test failed.");
    health.Disconnected("Synthetic disconnect test");
    if (health.Snapshot().State != "Disconnected")
        throw new InvalidOperationException("Gateway disconnect state test failed.");
    Console.WriteLine("HEALTH SELF-TEST PASSED: latency, API heartbeat, timeout and disconnect monitoring.");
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
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
var queue = new OfflineQueue(store.QueuePath(options.DeviceId.Value));
var state = store.LoadState(options.DeviceId.Value, 1);
var nextSequence = Math.Max(1, state.NextSequence);
var nextDtcScan = DateTimeOffset.MinValue;
var monitor = new GatewayHealthMonitor();
LocalHealthServer? healthServer = null;
try
{
    healthServer = new LocalHealthServer(monitor, options.StatusPort);
    Console.WriteLine($"Local gateway health API: http://127.0.0.1:{options.StatusPort}/health");
}
catch (SocketException ex)
{
    Console.WriteLine($"Local health API unavailable: {ex.Message}");
}

var reconnectDelay = TimeSpan.FromSeconds(2);
var isFirstConnection = true;
try
{
    while (!shutdown.IsCancellationRequested)
    {
        IElm327Transport? transport = null;
        var reconnectAttempt = !isFirstConnection;
        isFirstConnection = false;
        monitor.Connecting(options.Port!, reconnectAttempt);
        try
        {
            transport = new SerialElm327Transport(options.Port!, options.BaudRate);
            var elm = new Elm327Client(transport);
            elm.Initialize();
            var identity = new AdapterIdentityPin().VerifyOrPin(
                options.DeviceId.Value, elm.AdapterId, options.TrustAdapter, options.ReplaceAdapterPin);
            if (!identity.Matches)
            {
                monitor.IdentityMismatch("previously pinned identity", identity.Fingerprint);
                Console.Error.WriteLine("ADAPTER IDENTITY MISMATCH. Telemetry upload is blocked. If you intentionally replaced the adapter, review it and rerun with --replace-adapter-pin.");
                Environment.ExitCode = 4;
                break;
            }

            monitor.Connected(options.Port!, elm.AdapterId, identity.Status);
            Console.WriteLine($"Adapter: {elm.AdapterId}");
            Console.WriteLine($"Vehicle protocol: {elm.Protocol}");
            Console.WriteLine($"Identity: {identity.Status}");
            Console.WriteLine("Live connection monitoring started. Local health: /health; recent events: /events. Ctrl+C stops the gateway.");
            reconnectDelay = TimeSpan.FromSeconds(2);
            while (!shutdown.IsCancellationRequested)
            {
                var cycleStarted = DateTimeOffset.UtcNow;
                var timer = Stopwatch.StartNew();
                IReadOnlyList<PidReading> readings;
                readings = elm.ReadReadings();
                if (readings.Count == 0) throw new IOException("No supported live PID readings were returned by the vehicle ECU.");
                timer.Stop();
                monitor.RecordRead(timer.ElapsedMilliseconds);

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
                    monitor.RecordApiSuccess();
                    nextSequence++;
                    store.SaveState(options.DeviceId.Value, new GatewayState(nextSequence));
                    Console.WriteLine($"Accepted by AxonDrive API | sequence {sample.Sequence}");
                }
                catch (HttpRequestException ex) when (ex.StatusCode is not HttpStatusCode.Unauthorized and not HttpStatusCode.Forbidden and not HttpStatusCode.Conflict)
                {
                    monitor.RecordApiFailure(ex);
                    queue.Enqueue(sample);
                    nextSequence++;
                    store.SaveState(options.DeviceId.Value, new GatewayState(nextSequence));
                    Console.WriteLine($"API unavailable; sample {sample.Sequence} queued locally. Queue is bounded to 5,000 samples.");
                }
                await Task.Delay(options.Interval, shutdown.Token);
            }
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { break; }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
        {
            monitor.RecordConnectionFailure(ex);
            monitor.Disconnected(ex.Message);
            Console.Error.WriteLine($"Connection lost: {ex.Message}");
            Console.WriteLine($"Reconnecting in {reconnectDelay.TotalSeconds:0} seconds...");
            try { await Task.Delay(reconnectDelay, shutdown.Token); }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { break; }
            reconnectDelay = TimeSpan.FromSeconds(Math.Min(30, reconnectDelay.TotalSeconds * 2));
        }
        finally
        {
            transport?.Dispose();
        }
    }
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
finally
{
    healthServer?.Dispose();
}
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

internal sealed record Options(bool ListPorts, bool JsonOutput, string? ProbePort, bool SelfTest, bool HealthSelfTest, bool Simulate, bool Pair, bool TrustAdapter, bool ReplaceAdapterPin, int StatusPort, Guid? DeviceId, string? Port, string? ApiBase, int BaudRate, TimeSpan Interval)
{
    public static Options Parse(string[] args)
    {
        string? Get(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        bool Has(string name) => args.Contains(name, StringComparer.OrdinalIgnoreCase);
        Guid? id = Guid.TryParse(Get("--device-id"), out var parsed) ? parsed : null;
        var baud = int.TryParse(Get("--baud"), out var b) && b is >= 1200 and <= 921600 ? b : 38400;
        var intervalMs = int.TryParse(Get("--interval-ms"), out var ms) && ms is >= 1000 and <= 60000 ? ms : 2000;
        var statusPort = int.TryParse(Get("--status-port"), out var sp) && sp is >= 1024 and <= 65535 ? sp : 5183;
        return new Options(Has("--list-ports"), Has("--json"), Get("--probe-port"), Has("--self-test"), Has("--health-self-test"), Has("--simulate"), Has("--pair"), Has("--trust-adapter"), Has("--replace-adapter-pin"), statusPort, id,
            Get("--port"), Get("--api") ?? "http://127.0.0.1:5080", baud, TimeSpan.FromMilliseconds(intervalMs));
    }
}
