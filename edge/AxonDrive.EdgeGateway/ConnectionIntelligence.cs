using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AxonDrive.EdgeGateway;

internal sealed record GatewayEvent(DateTimeOffset TimestampUtc, string Type, string Severity, string Message, long? LatencyMs = null);

internal sealed record GatewayHealthSnapshot(
    DateTimeOffset UpdatedAtUtc,
    string State,
    string Port,
    string AdapterIdentity,
    string IdentityVerification,
    long LastCycleLatencyMs,
    double AverageCycleLatencyMs,
    long TimeoutCount,
    long FailureCount,
    int ReconnectCount,
    DateTimeOffset? ConnectedSinceUtc,
    DateTimeOffset? LastSuccessfulReadUtc,
    DateTimeOffset? LastApiSuccessUtc,
    string? LastError,
    IReadOnlyList<GatewayEvent> RecentEvents);

internal sealed class GatewayHealthMonitor
{
    private readonly object _gate = new();
    private readonly Queue<GatewayEvent> _events = new();
    private readonly Queue<long> _latencies = new();
    private readonly string _eventPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AxonDrive", "EdgeGateway", "connection-events.jsonl");
    private string _state = "Starting";
    private string _port = "";
    private string _adapter = "Unknown";
    private string _identity = "Unverified";
    private long _lastLatency;
    private long _timeouts;
    private long _failures;
    private int _consecutiveFailures;
    private int _reconnects;
    private DateTimeOffset? _connectedSince;
    private DateTimeOffset? _lastRead;
    private DateTimeOffset? _lastApi;
    private string? _lastError;

    public void Connecting(string port, bool reconnect)
    {
        lock (_gate)
        {
            _port = port;
            _state = "Connecting";
            if (reconnect) _reconnects++;
            AddEvent("connection.attempt", "info", reconnect ? $"Reconnecting to {port}." : $"Connecting to {port}.");
        }
    }

    public void Connected(string port, string adapter, string identityStatus)
    {
        lock (_gate)
        {
            _port = port;
            _adapter = adapter;
            _identity = identityStatus;
            _state = "Healthy";
            _connectedSince = DateTimeOffset.UtcNow;
            _lastError = null;
            AddEvent("connection.established", "success", $"Serial connection established on {port}; adapter identity: {identityStatus}.");
        }
    }

    public void RecordRead(long latencyMs)
    {
        lock (_gate)
        {
            _lastLatency = Math.Max(0, latencyMs);
            _lastRead = DateTimeOffset.UtcNow;
            _lastError = null;
            _latencies.Enqueue(_lastLatency);
            while (_latencies.Count > 30) _latencies.Dequeue();
            _consecutiveFailures = 0;
            _state = _lastLatency > 2500 ? "Degraded" : "Healthy";
            AddEvent("telemetry.read", _lastLatency > 2500 ? "warning" : "info", "Vehicle PID read cycle completed.", _lastLatency);
        }
    }

    public void RecordApiSuccess()
    {
        lock (_gate)
        {
            _lastApi = DateTimeOffset.UtcNow;
            AddEvent("gateway.api.accepted", "success", "Authenticated heartbeat/telemetry request accepted by AxonDrive API.");
        }
    }

    public void RecordApiFailure(Exception exception)
    {
        lock (_gate)
        {
            _lastError = SafeError(exception);
            AddEvent("gateway.api.failure", "warning", _lastError);
        }
    }

    public void RecordConnectionFailure(Exception exception)
    {
        lock (_gate)
        {
            _failures++;
            _consecutiveFailures++;
            if (exception is TimeoutException) _timeouts++;
            _lastError = SafeError(exception);
            _state = "Degraded";
            AddEvent(exception is TimeoutException ? "connection.timeout" : "connection.failure", "error", _lastError);
        }
    }

    public void Disconnected(string reason)
    {
        lock (_gate)
        {
            _state = "Disconnected";
            _connectedSince = null;
            AddEvent("connection.disconnected", "warning", reason);
        }
    }

    public void IdentityMismatch(string expected, string actual)
    {
        lock (_gate)
        {
            _state = "Identity mismatch";
            _lastError = "Adapter identity differs from the locally trusted identity pin.";
            AddEvent("identity.mismatch", "critical", $"Trusted adapter identity mismatch. Expected fingerprint {expected}; received {actual}.");
        }
    }

    public GatewayHealthSnapshot Snapshot()
    {
        lock (_gate)
        {
            var average = _latencies.Count == 0 ? 0 : Math.Round(_latencies.Average(), 1);
            var state = _state;
            if (state == "Healthy" && _lastRead is { } last && DateTimeOffset.UtcNow - last > TimeSpan.FromSeconds(15)) state = "Degraded";
            if (state == "Healthy" && (_lastLatency > 2500 || _consecutiveFailures > 0)) state = "Degraded";
            return new GatewayHealthSnapshot(DateTimeOffset.UtcNow, state, _port, _adapter, _identity,
                _lastLatency, average, _timeouts, _failures, _reconnects, _connectedSince,
                _lastRead, _lastApi, _lastError, _events.ToArray());
        }
    }

    private void AddEvent(string type, string severity, string message, long? latency = null)
    {
        var item = new GatewayEvent(DateTimeOffset.UtcNow, type, severity, message, latency);
        _events.Enqueue(item);
        while (_events.Count > 250) _events.Dequeue();
        try
        {
            var directory = Path.GetDirectoryName(_eventPath)!;
            Directory.CreateDirectory(directory);
            if (File.Exists(_eventPath) && new FileInfo(_eventPath).Length > 5 * 1024 * 1024)
            {
                var archive = _eventPath + ".1";
                if (File.Exists(archive)) File.Delete(archive);
                File.Move(_eventPath, archive);
            }
            File.AppendAllText(_eventPath, JsonSerializer.Serialize(item, new JsonSerializerOptions(JsonSerializerDefaults.Web)) + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string SafeError(Exception exception)
    {
        var message = exception.Message.Replace(Environment.NewLine, " ", StringComparison.Ordinal);
        return message.Length > 240 ? message[..240] : message;
    }
}

internal sealed class AdapterIdentityPin
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AxonDrive.AdapterIdentity.v1");
    private readonly string _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AxonDrive", "EdgeGateway", "identity-pins");

    public (bool Matches, bool Pinned, string Fingerprint, string Status) VerifyOrPin(Guid deviceId, string identity, bool trust, bool replace)
    {
        var normalized = string.Join(' ', identity.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalized)) return (false, false, "unknown", "Adapter returned no identity string");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, $"{deviceId:N}.identity.dpapi");
        if (!File.Exists(path))
        {
            if (!trust && !replace) return (true, false, hash[..12], "Unpinned — adapter identity has not been explicitly trusted");
            Save(path, hash);
            return (true, true, hash[..12], "Identity string pinned locally (not cryptographic hardware authentication)");
        }
        var protectedBytes = File.ReadAllBytes(path);
        var expected = Encoding.UTF8.GetString(ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser));
        if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(hash)))
            return (true, true, hash[..12], "Pinned identity string matches (not cryptographic hardware authentication)");
        if (replace)
        {
            Save(path, hash);
            return (true, true, hash[..12], "Identity pin explicitly replaced (not cryptographic hardware authentication)");
        }
        return (false, true, hash[..12], "Identity mismatch — connection blocked");
    }

    private static void Save(string path, string hash)
    {
        var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(hash), Entropy, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(path, protectedBytes);
    }
}

internal sealed class LocalHealthServer : IDisposable
{
    private readonly System.Net.Sockets.TcpListener _listener;
    private readonly GatewayHealthMonitor _monitor;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public LocalHealthServer(GatewayHealthMonitor monitor, int port)
    {
        _monitor = monitor;
        _listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
        _listener.Start(8);
        _loop = Task.Run(ServeAsync);
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            System.Net.Sockets.TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (System.Net.Sockets.SocketException) when (_stop.IsCancellationRequested) { break; }
            _ = Task.Run(() => HandleAsync(client, _stop.Token));
        }
    }

    private async Task HandleAsync(System.Net.Sockets.TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                using var buffer = new MemoryStream();
                var chunk = new byte[1024];
                string request;
                while (buffer.Length < 8192)
                {
                    var read = await stream.ReadAsync(chunk, cancellationToken);
                    if (read == 0) return;
                    buffer.Write(chunk, 0, read);
                    request = Encoding.ASCII.GetString(buffer.ToArray());
                    if (request.Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                }
                request = Encoding.ASCII.GetString(buffer.ToArray());
                var lines = request.Split("\r\n", StringSplitOptions.None);
                var first = lines.FirstOrDefault() ?? "";
                var parts = first.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var method = parts.ElementAtOrDefault(0) ?? "";
                var path = parts.ElementAtOrDefault(1) ?? "/";
                var origin = lines.FirstOrDefault(x => x.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase))?.Split(':', 2).ElementAtOrDefault(1)?.Trim();
                var cors = origin is "http://127.0.0.1:5173" or "http://localhost:5173"
                    ? $"Access-Control-Allow-Origin: {origin}\r\nVary: Origin\r\nAccess-Control-Allow-Methods: GET, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type\r\nAccess-Control-Allow-Private-Network: true\r\n"
                    : "";
                if (method == "OPTIONS") { await WriteResponseAsync(stream, 204, "No Content", "", cors, cancellationToken); return; }
                if (method != "GET") { await WriteResponseAsync(stream, 405, "Method Not Allowed", "{\"error\":\"method_not_allowed\"}", cors, cancellationToken); return; }
                object? payload = path.Split('?', 2)[0] switch
                {
                    "/health" => _monitor.Snapshot(),
                    "/events" => _monitor.Snapshot().RecentEvents,
                    "/" => new { service = "AxonDrive Edge Gateway local health API", endpoints = new[] { "/health", "/events" } },
                    _ => null
                };
                if (payload is null) { await WriteResponseAsync(stream, 404, "Not Found", "{\"error\":\"not_found\"}", cors, cancellationToken); return; }
                var body = JsonSerializer.Serialize(payload, Json);
                await WriteResponseAsync(stream, 200, "OK", body, cors, cancellationToken);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (System.Net.Sockets.SocketException) { }
        }
    }

    private static async Task WriteResponseAsync(Stream stream, int status, string reason, string body, string cors, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n{cors}\r\n");
        await stream.WriteAsync(header, ct);
        if (bytes.Length > 0) await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        _stop.Dispose();
    }
}
