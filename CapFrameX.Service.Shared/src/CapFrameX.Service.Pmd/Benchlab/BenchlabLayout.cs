// Ported from benchlab-pycore (https://github.com/BenchLab-io/benchlab-pycore): core/structures.py, core/sensor_translation.py and contracts/*.json.
// MIT License, Copyright (c) 2025 BENCHLAB; the whole text is in THIRD-PARTY-NOTICES.txt.
using System.Buffers.Binary;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Pmd.Benchlab;

/// <summary>What a BENCHLAB says at one moment.</summary>
/// <param name="Rails">The sums and then every line, by the names BENCHLAB's service for Windows has for them.</param>
/// <param name="Gpu">Watts into the graphics card.</param>
/// <param name="Cpu">Watts into the processor.</param>
/// <param name="System">Watts into the whole PC.</param>
internal sealed record BenchlabReading(IReadOnlyList<PowerRail> Rails, double Gpu, double Cpu, double System);

/// <summary>Where the powers lie in what one model with one firmware answers.</summary>
/// <remarks>
/// The answer has no frame and no checksum, and says nothing about its own form. The maker describes the form of every firmware in a file of its own
/// (<c>contracts/</c>), with the demand to refuse one that has none: read by the form of another one, it gives numbers that look right.
/// </remarks>
/// <param name="Length">How many bytes the answer has.</param>
/// <param name="Powers">Where the lines begin in it.</param>
/// <param name="Lines">What they are called, in their order.</param>
internal sealed record BenchlabLayout(int Length, int Powers, IReadOnlyList<string> Lines)
{
    /// <summary>The first BENCHLAB.</summary>
    public const byte First = 0x10;

    /// <summary>The BENCHLAB 2.</summary>
    public const byte Second = 0x11;

    // Of each line: millivolts in two bytes, two of nothing, milliamperes in four, milliwatts in four.
    private const int LineLength = 12;

    private static readonly string[] Cables = ["EPS1", "EPS2", "ATX3V", "ATX5V", "ATX5VSB", "ATX12V", "PCIE1", "PCIE2", "PCIE3", "HPWR1", "HPWR2"];

    // Parts of HPWR1 and HPWR2, and in no sum for that reason.
    private static readonly string[] Wires = [.. from cable in new[] { "HPWR1", "HPWR2" } from wire in Enumerable.Range(1, 6) select $"{cable} W{wire}"];

    /// <summary>The form of an answer; <c>null</c> for a model or a firmware nobody has described.</summary>
    /// <param name="product">The model, as the device says it.</param>
    /// <param name="firmware">The number of its firmware, likewise.</param>
    public static BenchlabLayout? For(byte product, byte firmware) => (product, firmware) switch
    {
        (First, >= 2 and <= 6) => new(216, 48, Cables),
        (First, 7) => new(232, 48, Cables),
        (Second, 3 or 4) => new(368, 56, [.. Cables, .. Wires]),
        (Second, >= 5 and <= 8) => new(384, 56, [.. Cables, .. Wires]),
        _ => null,
    };

    /// <summary>What an answer means.</summary>
    /// <param name="answer">All of it, <see cref="Length"/> bytes.</param>
    public BenchlabReading Read(ReadOnlySpan<byte> answer)
    {
        var lines = new PowerRail[Lines.Count];

        for (var line = 0; line < lines.Length; line++)
        {
            var at = answer[(Powers + (line * LineLength))..];

            lines[line] = new PowerRail(
                Lines[line],
                BinaryPrimitives.ReadInt16LittleEndian(at) / 1000d,
                BinaryPrimitives.ReadInt32LittleEndian(at[4..]) / 1000d,
                BinaryPrimitives.ReadInt32LittleEndian(at[8..]) / 1000d);
        }

        double Sum(Range cables) => lines[cables].Sum(line => line.Watts);

        double cpu = Sum(0..2), board = Sum(2..6), gpu = Sum(6..11), system = cpu + board + gpu;

        return new BenchlabReading(
            [new PowerRail("SYS", null, null, system), new PowerRail("CPU", null, null, cpu), new PowerRail("GPU", null, null, gpu), new PowerRail("MB", null, null, board), .. lines],
            gpu,
            cpu,
            system);
    }
}
