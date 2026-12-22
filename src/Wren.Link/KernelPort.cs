using System.IO.Ports;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Wren.Link;

/// <summary>
/// The byte stream to a Wren kernel's serial port: Wren 24's CH343P on USB, or a fake that
/// answers from the emulator. <see cref="KernelLink"/> speaks the frames over it.
/// </summary>
public interface IKernelPort : IDisposable
{
    /// <summary>What it is, for messages: the COM port's name.</summary>
    string Name { get; }

    /// <summary>The port has gone: its USB device was unplugged.</summary>
    bool Vanished { get; }

    void Write(byte[] data);

    /// <summary>Reads what has come, waiting up to timeoutMs for the first byte; 0 when nothing came.</summary>
    int Read(byte[] buffer, int timeoutMs);

    /// <summary>Resets the chip: a pulse on DTR, which Wren 24 wires to NRST.</summary>
    void PulseReset();

    /// <summary>A clock in milliseconds for timeouts: the computer's, or the emulator's.</summary>
    long Milliseconds { get; }
}

/// <summary>A Wren 24 found on a serial port (its CH343P's USB vendor is WCH, 1A86).</summary>
public sealed record KernelPortInfo(string Port, bool LikelyWren24)
{
    public override string ToString() => LikelyWren24 ? $"Wren 24 on {Port}" : $"{Port} (serial port)";
}

/// <summary>Wren 24's CH343P as a COM port, at 115200 baud, 8N1.</summary>
public sealed class SerialKernelPort : IKernelPort
{
    private readonly SerialPort port;

    /// <summary>
    /// Opens the port with DTR off: Wren 24's DTR pulls NRST low through D2, so a port held
    /// with DTR on would hold the chip in reset.
    /// </summary>
    public SerialKernelPort(string portName)
    {
        Name = portName;
        port = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One)
        {
            DtrEnable = false,
            RtsEnable = false,
            WriteTimeout = 2000,
        };
        try
        {
            port.Open();
            GC.SuppressFinalize(port.BaseStream);   // as SerialPorts.Open: the port is closed by Dispose
            port.DiscardInBuffer();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            port.Dispose();
            throw new LinkException($"Cannot open {portName}: {ex.Message} (is a terminal program, or Wren's own debugger, using it?)", ex);
        }
    }

    public string Name { get; }

    public bool Vanished => !SerialPorts.Names().Contains(Name);

    public long Milliseconds => Environment.TickCount64;

    /// <summary>
    /// A port that takes nothing (a Bluetooth serial port with nothing at its other end) times
    /// out: a LinkException, so that KernelDebugger.Find goes on to the next port.
    /// </summary>
    public void Write(byte[] data)
    {
        try
        {
            port.Write(data, 0, data.Length);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            throw new LinkException($"{Name} did not take what Wren sent: {ex.Message}", ex);
        }
    }

    public int Read(byte[] buffer, int timeoutMs)
    {
        port.ReadTimeout = Math.Max(1, timeoutMs);
        try
        {
            return port.Read(buffer, 0, buffer.Length);
        }
        catch (TimeoutException)
        {
            return 0;
        }
    }

    public void PulseReset()
    {
        port.DtrEnable = true;
        Thread.Sleep(5);
        port.DtrEnable = false;
    }

    public void Dispose()
    {
        try
        {
            port.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
    }

    /// <summary>Serial ports, those whose USB device is WCH's (a CH343P: Wren 24) first.</summary>
    public static IReadOnlyList<KernelPortInfo> Find()
    {
        var names = SerialPorts.Names();
        var wch = OperatingSystem.IsWindows() ? PortsOfVendor("VID_1A86") : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return names.Select(n => new KernelPortInfo(n, wch.Contains(n)))
            .OrderByDescending(p => p.LikelyWren24)
            .ThenBy(p => p.Port.Length).ThenBy(p => p.Port, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>COM ports whose USB device has this vendor id, from the registry's USB enumeration.</summary>
    [SupportedOSPlatform("windows")]
    private static HashSet<string> PortsOfVendor(string vendor)
    {
        var ports = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            if (usb == null) return ports;
            foreach (string device in usb.GetSubKeyNames().Where(n => n.StartsWith(vendor, StringComparison.OrdinalIgnoreCase)))
            {
                using var deviceKey = usb.OpenSubKey(device);
                if (deviceKey == null) continue;
                foreach (string instance in deviceKey.GetSubKeyNames())
                {
                    using var parameters = deviceKey.OpenSubKey(instance + @"\Device Parameters");
                    if (parameters?.GetValue("PortName") is string name) ports.Add(name);
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }
        return ports;
    }
}
