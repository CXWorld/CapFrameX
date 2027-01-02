using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace CapFrameX.Service.Linux.Tests.Pmd;

/// <summary>A pair of terminals of the kernel: one end is a serial port to whoever opens it, the other one is the device at it.</summary>
internal sealed class PseudoTerminal : IDisposable
{
    private const int ReadWriteNoTerminal = 0x2 | 0x100;

    private int _device;

    public PseudoTerminal()
    {
        _device = Check(posix_openpt(ReadWriteNoTerminal));
        Check(grantpt(_device));
        Check(unlockpt(_device));
        var name = new byte[128];
        Check(-ptsname_r(_device, name, name.Length));
        Port = Encoding.ASCII.GetString(name, 0, Array.IndexOf(name, (byte)0));
    }

    /// <summary>The file of the port.</summary>
    public string Port { get; }

    /// <summary>Sends as the device.</summary>
    public void Send(ReadOnlySpan<byte> bytes)
    {
        for (var left = bytes.ToArray(); left.Length > 0;)
        {
            left = left[Check((int)write(_device, left, left.Length))..];
        }
    }

    /// <summary>What was sent to the device; empty once nothing came for a while, or the port was closed.</summary>
    public byte[] Receive(int wait = 1000)
    {
        var entry = new PollEntry { File = _device, Wanted = 1 };
        var buffer = new byte[4096];

        if (poll(ref entry, 1, wait) <= 0)
        {
            return [];
        }

        return read(_device, buffer, buffer.Length) is > 0 and var count ? buffer[..(int)count] : [];
    }

    /// <summary>Pulls the device out.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _device, -1) is >= 0 and var device)
        {
            _ = close(device);
        }
    }

    private static int Check(int result) => result >= 0 ? result : throw new Win32Exception(Marshal.GetLastPInvokeError());

    [StructLayout(LayoutKind.Sequential)]
    private struct PollEntry
    {
        public int File;
        public short Wanted;
        public short Happened;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int posix_openpt(int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int grantpt(int file);

    [DllImport("libc", SetLastError = true)]
    private static extern int unlockpt(int file);

    [DllImport("libc", SetLastError = true)]
    private static extern int ptsname_r(int file, byte[] name, nint length);

    [DllImport("libc", SetLastError = true)]
    private static extern nint read(int file, byte[] buffer, nint count);

    [DllImport("libc", SetLastError = true)]
    private static extern nint write(int file, byte[] buffer, nint count);

    [DllImport("libc", SetLastError = true)]
    private static extern int poll(ref PollEntry entry, nint count, int timeout);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int file);
}
