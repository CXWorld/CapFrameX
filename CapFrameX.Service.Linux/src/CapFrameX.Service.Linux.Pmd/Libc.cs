using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CapFrameX.Service.Linux.Pmd;

/// <summary>What a serial port needs of the C library: the kernel's own calls and no more.</summary>
/// <remarks>
/// The speed is set by the kernel's <c>termios2</c> and not by the library's <c>cfsetspeed</c>: a call without a version gets the library's newest one, and since
/// glibc 2.42 that takes the speed as a number where it took a constant before. The numbers below are those of x86-64 and arm64.
/// </remarks>
internal static unsafe partial class Libc
{
    public const int OpenReadWrite = 0x2;
    public const int OpenNoControllingTerminal = 0x100;
    public const int OpenNonBlocking = 0x800;
    public const int OpenCloseOnExec = 0x80000;

    public const short PollIn = 0x1;
    public const short PollOut = 0x4;

    public const int NotPermitted = 1;
    public const int Interrupted = 4;
    public const int Again = 11;
    public const int AccessDenied = 13;

    public const nuint GetTermios2 = 0x802C542A;
    public const nuint SetTermios2 = 0x402C542B;
    public const nuint Flush = 0x540B;
    public const nuint Exclusive = 0x540C;
    public const nuint Shared = 0x540D;

    /// <summary>What <see cref="Flush"/> throws away: what came in and what has not gone out.</summary>
    public const nint Both = 2;

    /// <summary>Eight bits, a receiver, no lines of a modem to wait for, the lines dropped with the last close, and the speed as a number.</summary>
    public const uint RawControl = 0x30 | 0x80 | 0x800 | 0x400 | 0x1000;

    /// <summary>Where in <see cref="Termios2.Characters"/> the least number of bytes of a read is.</summary>
    public const int LeastBytes = 6;

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Open(string path, int flags, int mode);

    [LibraryImport("libc", EntryPoint = "poll", SetLastError = true)]
    public static partial int Poll(PollEntry* entries, nuint count, int timeout);

    [LibraryImport("libc", EntryPoint = "read", SetLastError = true)]
    public static partial nint Read(SafeHandle file, byte* buffer, nuint count);

    [LibraryImport("libc", EntryPoint = "write", SetLastError = true)]
    public static partial nint Write(SafeHandle file, byte* buffer, nuint count);

    [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    public static partial int Control(SafeHandle file, nuint request, Termios2* value);

    [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    public static partial int Control(SafeHandle file, nuint request, nint value);

    [LibraryImport("libc", EntryPoint = "eventfd", SetLastError = true)]
    public static partial int EventFile(uint initial, int flags);

    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int StatX(int directory, string path, int flags, uint mask, uint* buffer);

    /// <summary>The number of the group a file belongs to; <c>null</c> where that cannot be asked.</summary>
    public static uint? GroupOf(string path)
    {
        const int CurrentDirectory = -100;
        const uint Group = 0x10;

        // struct statx: 256 bytes, the group at 24.
        var buffer = stackalloc uint[64];

        try
        {
            return StatX(CurrentDirectory, path, 0, Group, buffer) == 0 ? buffer[6] : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary><c>struct pollfd</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PollEntry
    {
        public int File;
        public short Wanted;
        public short Happened;
    }

    /// <summary>The kernel's <c>struct termios2</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Termios2
    {
        public uint Input;
        public uint Output;
        public uint Control;
        public uint Local;
        public byte Discipline;
        public ControlCharacters Characters;
        public uint InputSpeed;
        public uint OutputSpeed;
    }

    /// <summary><c>c_cc</c> of it.</summary>
    [InlineArray(19)]
    public struct ControlCharacters
    {
        private byte _first;
    }
}
