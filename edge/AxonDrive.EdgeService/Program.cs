using AxonDrive.EdgeService;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var argsList = args.ToList();
try
{
    if (argsList.Contains("--configure", StringComparer.OrdinalIgnoreCase)) { ConfigurationWizard.Run(); return; }
    if (argsList.Contains("--validate-config", StringComparer.OrdinalIgnoreCase))
    {
        var config = new ConfigurationStore().Load();
        Console.WriteLine($"CONFIGURATION VALID: {config.Devices.Count} device(s); management port {config.ManagementPort}.");
        return;
    }
    if (argsList.Contains("--generate-update-key", StringComparer.OrdinalIgnoreCase)) { UpdateSecurity.GenerateKey(); return; }
    if (argsList.Contains("--self-test", StringComparer.OrdinalIgnoreCase)) { EdgeServiceSelfTest.Run(); return; }
    var signIndex = argsList.FindIndex(x => x.Equals("--sign-update-manifest", StringComparison.OrdinalIgnoreCase));
    if (signIndex >= 0)
    {
        if (signIndex + 1 >= argsList.Count) throw new ArgumentException("Specify a manifest path after --sign-update-manifest.");
        UpdateSecurity.SignManifest(argsList[signIndex + 1]); return;
    }
    var verifyIndex = argsList.FindIndex(x => x.Equals("--verify-update", StringComparison.OrdinalIgnoreCase));
    if (verifyIndex >= 0)
    {
        if (verifyIndex + 3 >= argsList.Count) throw new ArgumentException("Usage: --verify-update manifest.json manifest.json.sig package.zip");
        var manifest = UpdateSecurity.Verify(argsList[verifyIndex + 1], argsList[verifyIndex + 2], argsList[verifyIndex + 3]);
        Console.WriteLine($"UPDATE PACKAGE VERIFIED: version {manifest.Version}; SHA-256 and RSA-PSS signature valid; archive paths safe.");
        return;
    }

    var builder = Host.CreateApplicationBuilder(args);
    builder.Services.AddWindowsService(options => options.ServiceName = "AxonDriveEdgeService");
    builder.Services.AddSingleton<ConfigurationStore>();
    builder.Services.AddSingleton<RuntimeRegistry>();
    builder.Services.AddHostedService<GatewaySupervisor>();
    builder.Services.AddHostedService<LocalServiceApi>();
    await builder.Build().RunAsync();
}
catch (Exception ex)
{
    Console.Error.WriteLine($"AXON EDGE SERVICE ERROR: {ex.Message}");
    Environment.ExitCode = 1;
}
