using System.IO.Ports;
using System.Text;

namespace AxonDrive.EdgeGateway;

internal interface IElm327Transport : IDisposable
{
    string Send(string command, TimeSpan timeout);
}

internal sealed class SerialElm327Transport : IElm327Transport
{
    private readonly SerialPort _port;

    public SerialElm327Transport(string portName, int baudRate)
    {
        _port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            DtrEnable = false,
            RtsEnable = false,
            ReadTimeout = 250,
            WriteTimeout = 1500,
            Encoding = Encoding.ASCII,
            NewLine = "\r"
        };
        _port.Open();
        _port.DiscardInBuffer();
        _port.DiscardOutBuffer();
    }

    public string Send(string command, TimeSpan timeout)
    {
        if (!_port.IsOpen) throw new IOException("Bluetooth COM port is not open.");
        _port.DiscardInBuffer();
        _port.Write(command + "\r");
        var deadline = DateTime.UtcNow + timeout;
        var response = new StringBuilder();
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var value = _port.ReadChar();
                if (value == '>') return response.ToString();
                response.Append((char)value);
            }
            catch (TimeoutException) { }
        }
        throw new TimeoutException($"ELM327 timed out waiting for prompt after '{command}'.");
    }

    public void Dispose() => _port.Dispose();
}

internal sealed class SimulatedElm327Transport : IElm327Transport
{
    private readonly Dictionary<string, string> _responses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ATZ"] = "ELM327 v1.5\r\r",
        ["ATE0"] = "OK\r",
        ["ATL0"] = "OK\r",
        ["ATS0"] = "OK\r",
        ["ATH0"] = "OK\r",
        ["ATSP0"] = "OK\r",
        ["ATDP"] = "AUTO, ISO 15765-4 (CAN 11/500)\r",
        ["ATDPN"] = "A6\r",
        ["0100"] = "4100BE3FA813\r",
        ["0104"] = "41047D\r",
        ["0105"] = "41055D\r",
        ["010C"] = "410C1F40\r",
        ["010D"] = "410D41\r",
        ["010F"] = "410F2D\r",
        ["0110"] = "411001F4\r",
        ["0111"] = "411180\r",
        ["03"] = "4301180000\r",
        ["07"] = "4703000000\r"
    };

    public string Send(string command, TimeSpan timeout) =>
        _responses.TryGetValue(command.Trim(), out var response) ? response : "NO DATA\r";

    public void Dispose() { }
}
