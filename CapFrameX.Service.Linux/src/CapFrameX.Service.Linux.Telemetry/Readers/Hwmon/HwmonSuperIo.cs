using CapFrameX.Service.Linux.Telemetry.Sensors;
using CapFrameX.Service.Monitoring.Hardware.Motherboard;
using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;
using SensorType = CapFrameX.Service.Monitoring.Hardware.SensorType;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;

/// <summary>
/// A monitoring chip as the board tables want to see one, with the values the kernel's driver had for it when the hardware was discovered.
/// </summary>
internal sealed class HwmonSuperIo : ISuperIO
{
    private const int NuvotonVoltages = 16;
    private const int NuvotonFans = 7;

    private readonly IReadOnlyList<string?> _sources;
    private readonly Dictionary<(SensorType Type, int Index), Input> _inputs = [];

    private HwmonSuperIo(HwmonChip hwmon, Chip chip)
    {
        Hwmon = hwmon;
        Chip = chip;
        _sources = SuperIoLayout.TemperatureSources(chip);
    }

    /// <summary>One input: the channel of the kernel, and the factor to what the tables expect.</summary>
    public sealed record Input(HwmonChannel Channel, double Factor);

    /// <summary>The chip as the kernel shows it.</summary>
    public HwmonChip Hwmon { get; }

    /// <inheritdoc />
    public Chip Chip { get; }

    /// <inheritdoc />
    public float?[] Voltages { get; private set; } = [];

    /// <inheritdoc />
    public float?[] Temperatures { get; private set; } = [];

    /// <inheritdoc />
    public float?[] Fans { get; private set; } = [];

    /// <summary>Reads the chip once, or returns <c>null</c> for a chip that is none of the tables'.</summary>
    /// <param name="chip">The chip.</param>
    /// <param name="board">The mainboard; some chips are only told apart by it.</param>
    /// <param name="kernel">The kernel's version.</param>
    /// <param name="pass">Reads the files.</param>
    public static HwmonSuperIo? TryRead(HwmonChip chip, MainboardIdentity board, Version? kernel, ReadPass pass)
    {
        if (SuperIoLayout.Identify(chip.Name, board) is not { } model)
        {
            return null;
        }

        var superIo = new HwmonSuperIo(chip, model);

        foreach (var channel in chip.Channels.Where(channel => channel.Has("input")))
        {
            superIo.Map(channel, kernel);
        }

        var isNuvoton = !SuperIoLayout.IsIte(model);

        superIo.Voltages = superIo.Values(SensorType.Voltage, isNuvoton ? NuvotonVoltages : 0, pass);
        superIo.Temperatures = superIo.Values(SensorType.Temperature, superIo._sources.Count, pass);
        superIo.Fans = superIo.Values(SensorType.Fan, isNuvoton ? NuvotonFans : 0, pass);

        return superIo;
    }

    /// <summary>The channel behind an input, or <c>null</c> when this kernel has none for it.</summary>
    public Input? Find(SensorType type, int index) => _inputs.GetValueOrDefault((type, index));

    /// <inheritdoc />
    public bool IsVoltageMeasured(int index) => _inputs.ContainsKey((SensorType.Voltage, index));

    /// <inheritdoc />
    public SuperIoSource GetTemperatureSource(int index) => SuperIoLayout.Source(index >= 0 && index < _sources.Count ? _sources[index] : null);

    /// <inheritdoc />
    /// <remarks>The sensors read their files themselves; this object only says what they are.</remarks>
    public bool Update(SuperIoReadings readings) => false;

    /// <inheritdoc />
    public string GetReport() => string.Empty;

    /// <inheritdoc />
    public void Close()
    {
    }

    private void Map(HwmonChannel channel, Version? kernel)
    {
        switch (channel.Type)
        {
            case "in" when SuperIoLayout.Voltage(Hwmon.Name, Chip, channel.Number, channel.Label, kernel) is { } voltage:
                _inputs.TryAdd((SensorType.Voltage, voltage.Index), new Input(channel, voltage.Factor));
                break;

            case "fan" when SuperIoLayout.Fan(Chip, channel.Number) is { } fan:
                _inputs.TryAdd((SensorType.Fan, fan), new Input(channel, 1));
                break;

            case "temp" when SuperIoLayout.IsIte(Chip):
                _inputs.TryAdd((SensorType.Temperature, channel.Number - 1), new Input(channel, 0.001));
                break;

            // Several fans can follow a virtual temperature of their own; the first stands for the source.
            case "temp" when channel.Label is { } label && Position(SuperIoLayout.SourceOf(label)) is >= 0 and var position:
                _inputs.TryAdd((SensorType.Temperature, position), new Input(channel, 0.001));
                break;
        }
    }

    private int Position(string source)
    {
        for (var index = 0; index < _sources.Count; index++)
        {
            if (_sources[index] == source)
            {
                return index;
            }
        }

        return -1;
    }

    private float?[] Values(SensorType type, int least, ReadPass pass)
    {
        var inputs = _inputs.Where(input => input.Key.Type == type).ToArray();
        var values = new float?[Math.Max(least, inputs.Select(input => input.Key.Index + 1).DefaultIfEmpty().Max())];

        foreach (var ((_, index), input) in inputs)
        {
            values[index] = pass.Integer(Hwmon.File(input.Channel, "input")) is { } raw ? (float)(raw * input.Factor) : null;
        }

        return values;
    }
}
