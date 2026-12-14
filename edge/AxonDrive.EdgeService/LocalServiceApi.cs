using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AxonDrive.EdgeService;

internal sealed class LocalServiceApi(RuntimeRegistry registry, ILogger<LocalServiceApi> logger) : BackgroundService
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 5190);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { _listener.Start(16); }
        catch (SocketException ex) { logger.LogError(ex, "Local Edge Service API could not bind to 127.0.0.1:5190."); throw; }
        logger.LogInformation("Local Edge Service API listening on http://127.0.0.1:5190");
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(stoppingToken);
                _ = Task.Run(() => HandleAsync(client, stoppingToken), CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (stoppingToken.IsCancellationRequested) { }
        finally { _listener.Stop(); }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                using var buffer = new MemoryStream();
                var bytes = new byte[1024];
                while (buffer.Length < 8192)
                {
                    var read = await stream.ReadAsync(bytes, ct);
                    if (read == 0) return;
                    buffer.Write(bytes, 0, read);
                    if (Encoding.ASCII.GetString(buffer.ToArray()).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                }
                var lines = Encoding.ASCII.GetString(buffer.ToArray()).Split("\r\n", StringSplitOptions.None);
                var parts = (lines.FirstOrDefault() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var method = parts.ElementAtOrDefault(0) ?? "";
                var path = parts.ElementAtOrDefault(1)?.Split('?', 2)[0] ?? "/";
                var origin = lines.FirstOrDefault(x => x.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase))?.Split(':', 2).ElementAtOrDefault(1)?.Trim();
                var cors = origin is "http://127.0.0.1:5173" or "http://localhost:5173"
                    ? $"Access-Control-Allow-Origin: {origin}\r\nVary: Origin\r\nAccess-Control-Allow-Methods: GET, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type\r\nAccess-Control-Allow-Private-Network: true\r\n" : "";
                if (method == "OPTIONS") { await Respond(stream, 204, "No Content", "", cors, ct); return; }
                if (method != "GET") { await Respond(stream, 405, "Method Not Allowed", "{\"error\":\"method_not_allowed\"}", cors, ct); return; }
                object? payload = path switch
                {
                    "/health" => registry.Health(),
                    "/devices" => new { serviceName = "AxonDrive Edge Intelligence", updatedAtUtc = DateTimeOffset.UtcNow, devices = registry.Devices() },
                    "/events" => registry.Events(),
                    "/" => new { service = "AxonDrive Edge Intelligence", endpoints = new[] { "/health", "/devices", "/events" } },
                    _ => null
                };
                if (payload is null) { await Respond(stream, 404, "Not Found", "{\"error\":\"not_found\"}", cors, ct); return; }
                await Respond(stream, 200, "OK", JsonSerializer.Serialize(payload, Json), cors, ct);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (SocketException) { }
        }
    }

    private static async Task Respond(Stream stream, int status, string reason, string body, string cors, CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(body);
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {payload.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n{cors}\r\n");
        await stream.WriteAsync(header, ct);
        if (payload.Length > 0) await stream.WriteAsync(payload, ct);
        await stream.FlushAsync(ct);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _listener.Stop();
        return base.StopAsync(cancellationToken);
    }
}
