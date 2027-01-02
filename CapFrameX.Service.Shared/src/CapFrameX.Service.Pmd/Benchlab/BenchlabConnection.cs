// Ported from benchlab-pycore (https://github.com/BenchLab-io/benchlab-pycore): core/serial_io.py.
// MIT License, Copyright (c) 2025 BENCHLAB; the whole text is in THIRD-PARTY-NOTICES.txt.
using System.Diagnostics;

namespace CapFrameX.Service.Pmd.Benchlab;

/// <summary>Questions to a BENCHLAB and its answers.</summary>
/// <remarks>
/// <para>
/// A question is one byte. The answer has no frame and no checksum, and a question the device does not know gets none. So the number of bytes is all there is to
/// tell a good answer by: what does not have it exactly is none, and nothing that came before a question counts as its answer.
/// </para>
/// <para>Three questions are asked here, and none of them changes anything in the device.</para>
/// </remarks>
/// <param name="port">The open port. A read that hears nothing within its <see cref="Stream.ReadTimeout"/> answers with 0.</param>
internal sealed class BenchlabConnection(Stream port)
{
    /// <summary>How long an answer may take.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(500);

    /// <summary>The silence after which an answer whose length differs between the firmwares is over.</summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(50);

    private const byte Welcome = 0x00;
    private const byte ReadSensors = 0x01;
    private const byte ReadVendorData = 0x0E;
    private const byte Vendor = 0xEE;

    private readonly byte[] _buffer = new byte[1024];

    /// <summary>The model and its firmware; <c>null</c> where something else is at the port.</summary>
    /// <remarks>The numbers a BENCHLAB has on USB are those ST gives to everybody who builds something with its chips, so they alone say little.</remarks>
    public (byte Product, byte Firmware)? Identify()
    {
        for (var tries = 0; tries < 3; tries++)
        {
            // The newer firmwares say their name without being asked when somebody opens the port, and nobody knows how soon.
            Listen(Quiet);

            // The fourth byte, the patch of the newest firmwares, changes no form.
            if (Ask(Welcome, 9, 32).StartsWith("BENCHLAB"u8) && Ask(ReadVendorData, 3, 4) is [Vendor, var product, var firmware, ..])
            {
                return (product, firmware);
            }
        }

        return null;
    }

    /// <summary>Whether its readings have that many bytes, and nothing after them.</summary>
    /// <param name="length">How many they have to have.</param>
    public bool Fits(int length)
    {
        for (var tries = 0; tries < 3; tries++)
        {
            if (!Sensors(length).IsEmpty && Listen(Quiet) == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What the sensors say; empty where the answer does not come or does not have that many bytes.</summary>
    /// <param name="length">How many it has to have.</param>
    public ReadOnlySpan<byte> Sensors(int length) => Ask(ReadSensors, length, length);

    /// <summary>Hears what comes unasked, and how much that is.</summary>
    /// <param name="wait">For how long.</param>
    private int Listen(TimeSpan wait)
    {
        var count = 0;

        for (var since = Stopwatch.GetTimestamp(); wait - Stopwatch.GetElapsedTime(since) is { Ticks: > 0 } left;)
        {
            count += Read(0, left);
        }

        return count;
    }

    private ReadOnlySpan<byte> Ask(byte question, int least, int most)
    {
        // Something else than a BENCHLAB may never stop sending.
        for (var reads = 0; reads < 64 && Read(0, TimeSpan.Zero) > 0; reads++)
        {
        }

        port.Write([question]);

        var count = 0;
        var since = Stopwatch.GetTimestamp();

        while (count < most)
        {
            var left = count < least ? Patience - Stopwatch.GetElapsedTime(since) : Quiet;

            if (left <= TimeSpan.Zero)
            {
                break;
            }

            var read = Read(count, left);

            if (read == 0 && count >= least)
            {
                break;
            }

            count += read;
        }

        return count >= least && count <= most ? _buffer.AsSpan(0, count) : [];
    }

    private int Read(int at, TimeSpan wait)
    {
        port.ReadTimeout = (int)Math.Ceiling(wait.TotalMilliseconds);

        return port.Read(_buffer, at, _buffer.Length - at);
    }
}
