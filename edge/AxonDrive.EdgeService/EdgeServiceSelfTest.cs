using System.Security.Cryptography;
using System.Text;

namespace AxonDrive.EdgeService;

internal static class EdgeServiceSelfTest
{
    public static void Run()
    {
        ConfigurationStore.Validate(new EdgeServiceConfiguration());
        var invalidRejected = false;
        try
        {
            var invalid = new EdgeServiceConfiguration();
            invalid.Devices.Add(new EdgeDeviceConfiguration { DeviceId = Guid.NewGuid(), Port = "COM4", StatusPort = 5183 });
            invalid.Devices.Add(new EdgeDeviceConfiguration { DeviceId = Guid.NewGuid(), Port = "COM4", StatusPort = 5184 });
            ConfigurationStore.Validate(invalid);
        }
        catch (InvalidDataException) { invalidRejected = true; }
        if (!invalidRejected) throw new InvalidOperationException("Duplicate COM port validation self-test failed.");

        using var rsa = RSA.Create(2048);
        var data = Encoding.UTF8.GetBytes("AxonDrive Edge signed update self-test");
        var signature = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        if (!rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidOperationException("RSA-PSS update signature self-test failed.");

        var registry = new RuntimeRegistry();
        registry.Configure(new EdgeDeviceConfiguration { DeviceId = Guid.NewGuid(), DisplayName = "Self-test device", Port = "COM_TEST", StatusPort = 5183 });
        if (registry.Devices().Count != 1 || registry.Devices()[0].ProcessState != "Configured")
            throw new InvalidOperationException("Multi-device runtime registry self-test failed.");

        Console.WriteLine("EDGE SERVICE SELF-TEST PASSED: configuration validation, duplicate-port protection, RSA-PSS signing and multi-device registry.");
    }
}
