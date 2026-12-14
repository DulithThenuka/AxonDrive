using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AxonDrive.EdgeGateway;

internal sealed class SecureStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AxonDrive.EdgeGateway.v1");
    private readonly string _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AxonDrive", "EdgeGateway");

    public void SaveToken(Guid deviceId, string token)
    {
        Directory.CreateDirectory(_root);
        var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(TokenPath(deviceId), protectedBytes);
    }

    public string LoadToken(Guid deviceId)
    {
        var protectedBytes = File.ReadAllBytes(TokenPath(deviceId));
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser));
    }

    public GatewayState LoadState(Guid deviceId, int fallback) =>
        File.Exists(StatePath(deviceId))
            ? JsonSerializer.Deserialize<GatewayState>(File.ReadAllText(StatePath(deviceId))) ?? new GatewayState(fallback)
            : new GatewayState(fallback);

    public void SaveState(Guid deviceId, GatewayState state)
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(StatePath(deviceId), JsonSerializer.Serialize(state));
    }

    public string QueuePath(Guid deviceId)
    {
        Directory.CreateDirectory(_root);
        return Path.Combine(_root, $"{deviceId:N}.queue.jsonl");
    }

    private string TokenPath(Guid id) => Path.Combine(_root, $"{id:N}.token.dpapi");
    private string StatePath(Guid id) => Path.Combine(_root, $"{id:N}.state.json");
}
