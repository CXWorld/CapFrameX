using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CapFrameX.Service.Linux.Pmd;

/// <summary>An open serial port: eight data bits, no parity, one stop bit, every byte as it comes.</summary>
/// <remarks>
/// <para>Two threads may use it, one that reads and one that writes or closes. Closing ends a read that waits, with an <see cref="ObjectDisposedException"/>.</para>
/// <para>
/// A read hands out what is there and waits where nothing is, for <see cref="ReadTimeout"/> at most; then it answers with 0. That is not the end, as it is with
/// other streams: a port that is gone is an <see cref="IOException"/>.
/// </para>
/// </remarks>
internal sealed unsafe class SerialPort : Stream
{
    private readonly SafeFileHandle _port;
    private readonly SafeFileHandle _closing;
    private readonly string _path;
    private readonly int _gather;
    private int _closed;

    private SerialPort(SafeFileHandle port, SafeFileHandle closing, string path, int gather) => (_port, _closing, _path, _gather) = (port, closing, path, gather);

    /// <summary>Opens one, and keeps other programs out of it.</summary>
    /// <param name="path">Its file, <c>/dev/ttyUSB0</c>.</param>
    /// <param name="baudRate">Its speed.</param>
    /// <param name="gather">
    /// How many milliseconds a read goes on waiting once something has come. A device that never stops sending would otherwise wake the reader with every packet
    /// on the wire, a thousand times a second. The kernel keeps four thousand bytes for it meanwhile.
    /// </param>
    /// <exception cref="UnauthorizedAccessException">The user may not.</exception>
    /// <exception cref="IOException">It cannot be opened, or another program has it.</exception>
    public static SerialPort Open(string path, int baudRate, int gather = 0)
    {
        // Without waiting, neither here for the line of a modem nor in a read.
        var file = Libc.Open(path, Libc.OpenReadWrite | Libc.OpenNoControllingTerminal | Libc.OpenNonBlocking | Libc.OpenCloseOnExec, 0);

        if (file < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            throw error is Libc.AccessDenied or Libc.NotPermitted
                ? new UnauthorizedAccessException($"{path}: {Marshal.GetPInvokeErrorMessage(error)}")
                : Failure($"{path} cannot be opened", error);
        }

        var port = new SafeFileHandle(file, ownsHandle: true);
        SafeFileHandle? closing = null;

        try
        {
            Check(Libc.Control(port, Libc.Exclusive, 0), path);

            Libc.Termios2 settings;
            Check(Libc.Control(port, Libc.GetTermios2, &settings), path);
            (settings.Input, settings.Output, settings.Local, settings.Control) = (0, 0, 0, Libc.RawControl);
            (settings.InputSpeed, settings.OutputSpeed) = ((uint)baudRate, (uint)baudRate);
            settings.Characters[Libc.LeastBytes] = 1;
            Check(Libc.Control(port, Libc.SetTermios2, &settings), path);

            closing = new SafeFileHandle(Check(Libc.EventFile(0, Libc.OpenNonBlocking | Libc.OpenCloseOnExec), path), ownsHandle: true);

            return new SerialPort(port, closing, path, gather);
        }
        catch
        {
            closing?.Dispose();
            port.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanWrite => true;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanTimeout => true;

    /// <inheritdoc />
    public override int ReadTimeout { get; set; } = 500;

    /// <inheritdoc />
    public override int WriteTimeout { get; set; } = 500;

    /// <inheritdoc />
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc />
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);

        return Read(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc />
    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty || !Wait(Libc.PollIn, ReadTimeout))
        {
            return 0;
        }

        if (_gather > 0)
        {
            Wait(0, _gather);
        }

        while (true)
        {
            nint read;

            fixed (byte* at = buffer)
            {
                read = Libc.Read(_port, at, (nuint)buffer.Length);
            }

            if (read > 0)
            {
                return (int)read;
            }

            var error = read == 0 ? 0 : Marshal.GetLastPInvokeError();

            switch (error)
            {
                case Libc.Interrupted:
                    continue;

                case Libc.Again:
                    return 0;

                // The end of a port is a device that was pulled out.
                case 0:
                    throw new IOException($"{_path} is gone.");

                default:
                    throw Failure($"{_path} cannot be read", error);
            }
        }
    }

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        Write(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc />
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            if (!Wait(Libc.PollOut, WriteTimeout))
            {
                throw new TimeoutException($"{_path} takes nothing.");
            }

            nint written;

            fixed (byte* at = buffer)
            {
                written = Libc.Write(_port, at, (nuint)buffer.Length);
            }

            if (written >= 0)
            {
                buffer = buffer[(int)written..];
            }
            else if (Marshal.GetLastPInvokeError() is var error and not (Libc.Interrupted or Libc.Again))
            {
                throw Failure($"{_path} cannot be written to", error);
            }
        }
    }

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _closed, 1) == 0)
        {
            // Wakes whoever waits. The handles themselves stay until he has let go of them.
            ulong one = 1;
            _ = Libc.Write(_closing, (byte*)&one, sizeof(ulong));

            // What a device no longer takes would hold up the close for half a minute.
            _ = Libc.Control(_port, Libc.Flush, Libc.Both);

            // It would stay closed to others for as long as somebody still has it open from before.
            _ = Libc.Control(_port, Libc.Shared, 0);
            _port.Dispose();
            _closing.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Waits until something is so, or for the time alone.</summary>
    /// <param name="wanted">What: one of <see cref="Libc.PollIn"/> and <see cref="Libc.PollOut"/>, or nothing.</param>
    /// <param name="timeout">For how many milliseconds.</param>
    /// <returns>Whether it is, which includes a port that is gone: the next call says that.</returns>
    private bool Wait(short wanted, int timeout)
    {
        ObjectDisposedException.ThrowIf(_closed != 0, this);

        bool port = false, closing = false;

        try
        {
            _closing.DangerousAddRef(ref closing);
            _port.DangerousAddRef(ref port);

            var entries = stackalloc Libc.PollEntry[2];
            entries[0] = new Libc.PollEntry { File = (int)_closing.DangerousGetHandle(), Wanted = Libc.PollIn };
            entries[1] = new Libc.PollEntry { File = (int)_port.DangerousGetHandle(), Wanted = wanted };

            // A port that is gone is always reported, and there is nothing to wait for with it.
            var count = wanted == 0 ? 1u : 2u;

            for (var since = Stopwatch.GetTimestamp(); ;)
            {
                var left = Math.Max(0, timeout - (int)Stopwatch.GetElapsedTime(since).TotalMilliseconds);
                var happened = Libc.Poll(entries, count, left);

                if (happened < 0 && Marshal.GetLastPInvokeError() is var error and not Libc.Interrupted)
                {
                    throw Failure($"{_path} cannot be waited for", error);
                }

                if (happened >= 0)
                {
                    ObjectDisposedException.ThrowIf(entries[0].Happened != 0, this);

                    return happened > 0;
                }
            }
        }
        finally
        {
            if (port)
            {
                _port.DangerousRelease();
            }

            if (closing)
            {
                _closing.DangerousRelease();
            }
        }
    }

    private static int Check(int result, string path) =>
        result >= 0 ? result : throw Failure($"{path} is no serial port that could be used", Marshal.GetLastPInvokeError());

    private static IOException Failure(string what, int error) => new($"{what}: {Marshal.GetPInvokeErrorMessage(error)}", error);
}
