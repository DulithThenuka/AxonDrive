using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AxonDrive.EdgeService;

internal sealed class GatewaySupervisor(ConfigurationStore store, RuntimeRegistry registry, ILogger<GatewaySupervisor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var config = store.Load();
        var gatewayPath = string.IsNullOrWhiteSpace(config.GatewayExecutablePath)
            ? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "EdgeGateway", "AxonDrive.EdgeGateway.exe"))
            : Path.GetFullPath(config.GatewayExecutablePath);
        if (!File.Exists(gatewayPath)) throw new FileNotFoundException("AxonDrive Edge Gateway executable was not found. Install both EdgeGateway and EdgeService folders side by side.", gatewayPath);

        foreach (var device in config.Devices) registry.Configure(device);
        var enabled = config.Devices.Where(x => x.Enabled).ToArray();
        registry.AddEvent("service.started", "success", "service", $"Edge Service started with {enabled.Length} enabled device agent(s).");
        if (enabled.Length == 0)
        {
            logger.LogWarning("No enabled OBD gateway devices are configured. Run --configure and restart the service.");
            await Task.Delay(Timeout.Infinite, stoppingToken);
            return;
        }
        await Task.WhenAll(enabled.Select(device => RunDeviceAsync(device, config.ApiBaseUrl, gatewayPath, stoppingToken)));
    }

    private async Task RunDeviceAsync(EdgeDeviceConfiguration device, string apiBase, string gatewayPath, CancellationToken stoppingToken)
    {
        var restartCount = 0;
        var delaySeconds = 2;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        while (!stoppingToken.IsCancellationRequested)
        {
            var tokenPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AxonDrive", "EdgeGateway", $"{device.DeviceId:N}.token.dpapi");
            if (!File.Exists(tokenPath))
            {
                registry.NeedsPairing(device);
                try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); } catch (OperationCanceledException) { break; }
                continue;
            }
            Process? process = null;
            CancellationTokenSource? monitorStop = null;
            Task? healthTask = null;
            try
            {
                var start = new ProcessStartInfo(gatewayPath)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(gatewayPath)!
                };
                start.ArgumentList.Add("--device-id"); start.ArgumentList.Add(device.DeviceId.ToString("D"));
                start.ArgumentList.Add("--port"); start.ArgumentList.Add(device.Port);
                start.ArgumentList.Add("--baud"); start.ArgumentList.Add(device.BaudRate.ToString());
                start.ArgumentList.Add("--api"); start.ArgumentList.Add(apiBase);
                start.ArgumentList.Add("--status-port"); start.ArgumentList.Add(device.StatusPort.ToString());
                start.ArgumentList.Add("--interval-ms"); start.ArgumentList.Add(device.IntervalMs.ToString());
                process = new Process { StartInfo = start, EnableRaisingEvents = true };
                process.OutputDataReceived += (_, e) => { if (e.Data is not null) EdgeServiceLog.Write(new { timestampUtc = DateTimeOffset.UtcNow, level = "info", device = device.DisplayName, message = e.Data }); };
                process.ErrorDataReceived += (_, e) => { if (e.Data is not null) EdgeServiceLog.Write(new { timestampUtc = DateTimeOffset.UtcNow, level = "error", device = device.DisplayName, message = e.Data }); };
                if (!process.Start()) throw new InvalidOperationException($"Could not start gateway for {device.DisplayName}.");
                restartCount = Math.Max(0, restartCount);
                registry.Started(device, process.Id, restartCount);
                process.BeginOutputReadLine(); process.BeginErrorReadLine();
                monitorStop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                healthTask = MonitorDeviceHealthAsync(device, http, monitorStop.Token);
                await process.WaitForExitAsync(stoppingToken);
                registry.Exited(device, process.ExitCode, restartCount, process.ExitCode == 0 ? null : $"Gateway process exited with code {process.ExitCode}.");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
            {
                registry.Failed(device, ex.Message, restartCount);
                logger.LogError(ex, "Gateway agent failed for {DeviceName}", device.DisplayName);
            }
            finally
            {
                if (monitorStop is not null)
                {
                    monitorStop.Cancel();
                    if (healthTask is not null) { try { await healthTask; } catch (OperationCanceledException) { } }
                    monitorStop.Dispose();
                }
                if (process is not null)
                {
                    try { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(CancellationToken.None); } } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                    process.Dispose();
                }
            }
            if (stoppingToken.IsCancellationRequested) break;
            restartCount++;
            var delay = TimeSpan.FromSeconds(delaySeconds);
            registry.AddEvent("gateway.restart.scheduled", "warning", device.DisplayName, $"Restart {restartCount} scheduled in {delay.TotalSeconds:0} seconds.");
            try { await Task.Delay(delay, stoppingToken); } catch (OperationCanceledException) { break; }
            delaySeconds = Math.Min(30, delaySeconds * 2);
        }
        registry.AddEvent("gateway.agent.stopped", "info", device.DisplayName, "Device agent stopped with the Windows service.");
    }

    private async Task MonitorDeviceHealthAsync(EdgeDeviceConfiguration device, HttpClient http, CancellationToken cancellationToken)
    {
        string? previousState = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var response = await http.GetAsync($"http://127.0.0.1:{device.StatusPort}/health", cancellationToken);
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
                var state = json.RootElement.TryGetProperty("state", out var value) ? value.GetString() ?? "Unknown" : "Unknown";
                var error = json.RootElement.TryGetProperty("lastError", out var lastError) ? lastError.GetString() : null;
                registry.Health(device, state, error);
                if (!string.Equals(previousState, state, StringComparison.Ordinal))
                    registry.AddEvent("gateway.health.changed", state == "Healthy" ? "success" : "warning", device.DisplayName, $"Vehicle gateway health changed to {state}.");
                previousState = state;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                registry.Health(device, "Unavailable", ex.Message);
                if (!string.Equals(previousState, "Unavailable", StringComparison.Ordinal))
                    registry.AddEvent("gateway.health.unavailable", "warning", device.DisplayName, ex.Message);
                previousState = "Unavailable";
            }
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
        }
    }
}
