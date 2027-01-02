#nullable enable

using System.Globalization;
using System.Runtime.Versioning;
using CapFrameX.Service.Pmd;
using Microsoft.Win32;
using RJCP.IO.Ports;

namespace CapFrameX.Service.Windows.Pmd;

/// <summary>The serial ports of this PC.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsSerialPorts
{
    /// <summary>Opens one as a Powenetics wants it.</summary>
    /// <param name="port">One of <see cref="Names"/>.</param>
    public static Stream Open(string port)
    {
        var stream = new SerialPortStream(port, PoweneticsMeter.BaudRate, 8, Parity.None, StopBits.One) { ReadTimeout = 500, WriteTimeout = 500 };

        try
        {
            stream.Open();
        }
        catch
        {
            stream.Dispose();

            throw;
        }

        return stream;
    }

    /// <summary>The ports Windows has now, COM2 before COM10.</summary>
    public static IReadOnlyList<string> Names()
    {
        using var map = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");

        return [.. (map?.GetValueNames() ?? [])
            .Select(name => map!.GetValue(name) as string)
            .OfType<string>()
            .Where(name => name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name.Length)
            .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)];
    }
}
