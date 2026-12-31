// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using CapFrameX.Service.Monitoring.Contracts;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc.EC;

/// <summary>
/// The embedded controller of the mainboard, with the sensors known for the board model. Every register costs a
/// conversation with the controller, so only the registers of sensors in use are read, at most once per
/// <see cref="RefreshInterval" />.
/// </summary>
internal abstract partial class EmbeddedController : Hardware
{
    /// <summary>
    /// Minimum time between two reads of the controller.
    /// </summary>
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a controller that stopped answering is left alone. Every other sensor waits while it is asked.
    /// </summary>
    internal static readonly TimeSpan RestAfterTimeout = TimeSpan.FromSeconds(30);

    private readonly Func<long> _clockMilliseconds;
    private readonly MainboardSensorDemand _demand;
    private readonly Sensor[] _sensors;
    private readonly EmbeddedControllerSource[] _sources;
    private long _restsUntil = long.MinValue;
    private int _timeouts;

    protected EmbeddedController(IEnumerable<EmbeddedControllerSource> sources, MainboardSensorNames names, int chipPosition, ISettings settings, ISensorConfig sensorConfig, Func<long> clockMilliseconds = null, MainboardAddition addition = null)
        : base("Embedded Controller", new Identifier("lpc", "ec"), settings)
    {
        _clockMilliseconds = clockMilliseconds ?? (() => Environment.TickCount64);

        // Sorted by address and so by bank, which keeps the bank switches few. The order also numbers the sensors in
        // their identifiers, as in CapFrameX.Service.Monitoring. On a board users reported the order of its entry does: a sensor
        // that is added later must not take the number of another one.
        EmbeddedControllerSource[] given = sources.ToArray();
        _sources = given.OrderBy(source => source.Register).ToArray();
        _sensors = new Sensor[_sources.Length];

        // By position, as some boards of the tables have a sensor twice.
        IEnumerable<int> positions = Enumerable.Range(0, _sources.Length);
        if (addition != null)
            positions = positions.OrderBy(position => Array.IndexOf(given, _sources[position]));

        var indices = new Dictionary<SensorType, int>();
        foreach (int i in positions)
        {
            EmbeddedControllerSource source = _sources[i];
            int index = indices.GetValueOrDefault(source.Type);
            indices[source.Type] = index + 1;

            string unified = MainboardSensorNames.Unify(source.Type, source.Name);
            _sensors[i] = new Sensor(names.Claim(source.Type, unified, addition?.IsEstimate(source.Name) == true), index, source.Type, this, settings)
            {
                PresentationSortKey = MainboardSensorNames.SortKey(source.Type, unified, chipPosition, index)
            };
        }

        foreach (Sensor sensor in _sensors.OrderBy(sensor => sensor.PresentationSortKey, MainboardSensorNames.SortKeyOrder))
            ActivateSensor(sensor);

        // Selecting a register bank writes to the controller while the firmware uses it, so it is not touched before
        // somebody chooses one of its sensors.
        _demand = new MainboardSensorDemand(_sensors,
                                            sensorConfig,
                                            new RefreshThrottle(RefreshInterval, clockMilliseconds: _clockMilliseconds),
                                            onlyChosen: true,
                                            clockMilliseconds: _clockMilliseconds);
    }

    /// <inheritdoc />
    public override HardwareType HardwareType => HardwareType.EmbeddedController;

    /// <summary>
    /// The controller of a board, or null if none is known for it. An unknown board is never probed: selecting a register
    /// bank writes to the controller.
    /// </summary>
    internal static EmbeddedController Create(MainboardIdentity identity, MainboardSensorNames names, int chipPosition, ISettings settings, ISensorConfig sensorConfig)
    {
        MainboardAddition addition = MainboardAdditions.Find(identity);
        if (!TryGetBoard(addition?.ControllerOf ?? identity.Model, out BoardInfo board) || Environment.OSVersion.Platform != PlatformID.Win32NT)
            return null;

        if (board.Family == BoardFamily.CrOS)
        {
            try
            {
                return ChromeOSEmbeddedController.Create(names, chipPosition, settings, sensorConfig);
            }
            catch (System.IO.IOException)
            {
                // A missing or inaccessible EC must not prevent motherboard discovery.
                return null;
            }
        }

        return new WindowsEmbeddedController(GetSources(identity),
                                             names,
                                             chipPosition,
                                             settings,
                                             sensorConfig,
                                             !_familiesWithoutBanks.Contains(board.Family),
                                             addition);
    }

    /// <summary>
    /// The registers known for a board, by its model or by an entry of our own.
    /// </summary>
    internal static IReadOnlyList<EmbeddedControllerSource> GetSources(MainboardIdentity identity)
    {
        MainboardAddition addition = MainboardAdditions.Find(identity);
        return addition == null
            ? GetSources(identity.Model)
            : GetSources(addition.ControllerOf)
                .Where(source => addition.ControllerSensors.Contains(source.Name))
                .OrderBy(source => Array.IndexOf(addition.ControllerSensors, source.Name))
                .ToArray();
    }

    /// <summary>
    /// The registers known for a board model.
    /// </summary>
    internal static IReadOnlyList<EmbeddedControllerSource> GetSources(Model model)
        => TryGetBoard(model, out BoardInfo board) && board.Family != BoardFamily.CrOS ? GetSources(board) : [];

    private static EmbeddedControllerSource[] GetSources(BoardInfo board)
        => board.Sensors.Select(sensor => _knownSensors[board.Family][sensor]).ToArray();

    private static bool TryGetBoard(Model model, out BoardInfo board)
    {
        board = _boards.FirstOrDefault(candidate => candidate.Models.Contains(model));
        return board.Models != null;
    }

    /// <inheritdoc />
    public override void Update()
    {
        if (!_demand.TryBeginRead())
            return;

        if (_clockMilliseconds() < _restsUntil)
        {
            _demand.EndRead(false);
            return;
        }

        var registers = new List<ushort>();
        for (int i = 0; i < _sources.Length; i++)
        {
            if (_demand.IsDue(i))
                registers.AddRange(Enumerable.Range(_sources[i].Register, _sources[i].Size).Select(register => (ushort)register));
        }

        byte[] data = new byte[registers.Count];
        try
        {
            using IEmbeddedControllerIO embeddedControllerIO = AcquireIOInterface();
            embeddedControllerIO.Read(registers.ToArray(), data);
        }
        catch (IOException exception)
        {
            // A single one can be the firmware at work.
            if (exception is TimeoutIOException && ++_timeouts > 1)
                _restsUntil = _clockMilliseconds() + (long)RestAfterTimeout.TotalMilliseconds;

            _demand.EndRead(false);
            return;
        }

        _timeouts = 0;
        _demand.EndRead(true);

        int offset = 0;
        for (int i = 0; i < _sources.Length; i++)
        {
            if (!_demand.IsDue(i))
                continue;

            EmbeddedControllerSource source = _sources[i];
            int? value = DecodeRawSensorValue(source, data, offset);
            offset += source.Size;
            _sensors[i].Value = value.HasValue && !IsBlank(source, value.Value) ? (value.Value * source.Factor) + source.Offset : null;
        }
    }

    /// <inheritdoc />
    public override string GetReport()
    {
        StringBuilder r = new();

        r.AppendLine("EC " + GetType().Name);
        r.AppendLine("Embedded Controller Registers");
        r.AppendLine();
        r.AppendLine("      00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F");
        r.AppendLine();

        try
        {
            using IEmbeddedControllerIO embeddedControllerIO = AcquireIOInterface();
            ushort[] src = new ushort[0x100];
            byte[] data = new byte[0x100];
            for (ushort i = 0; i < src.Length; ++i)
            {
                src[i] = i;
            }

            embeddedControllerIO.Read(src, data);
            for (int i = 0; i <= 0xF; ++i)
            {
                r.Append(" ");
                r.Append((i << 4).ToString("X2", CultureInfo.InvariantCulture));
                r.Append("  ");
                for (int j = 0; j <= 0xF; ++j)
                {
                    byte address = (byte)(i << 4 | j);
                    r.Append(" ");
                    r.Append(data[address].ToString("X2", CultureInfo.InvariantCulture));
                }

                r.AppendLine();
            }
        }
        catch (IOException e)
        {
            r.AppendLine(e.Message);
        }

        return r.ToString();
    }

    // What a temperature header shows with nothing connected depends on the generation of the controller: Linux
    // (asus-ec-sensors) knows these three values, the tables only -40.
    private static bool IsBlank(EmbeddedControllerSource source, int value) => source.Blank != int.MaxValue && (value == source.Blank || value is -62 or -60 or -40);

    /// <summary>
    /// Opens the way to the controller for one read. The caller disposes it.
    /// </summary>
    /// <exception cref="IOException">Another program holds the controller.</exception>
    protected abstract IEmbeddedControllerIO AcquireIOInterface();

    /// <summary>
    /// Decodes a sensor's register bytes into an unscaled value.
    /// </summary>
    /// <param name="source">The register size, byte order, and sensor type.</param>
    /// <param name="data">The register bytes read for the update.</param>
    /// <param name="offset">The position of the sensor's first byte in the buffer.</param>
    /// <returns>
    /// The unscaled value, or <see langword="null"/> for a protocol status that carries no measurement.
    /// </returns>
    protected virtual int? DecodeRawSensorValue(EmbeddedControllerSource source, byte[] data, int offset)
    {
        int high = source.IsLittleEndian ? 1 : 0;
        int low = source.IsLittleEndian ? 0 : 1;

        return source.Size switch
        {
            1 => source.Type == SensorType.Temperature ? unchecked((sbyte)data[offset]) : (int)data[offset],
            2 => unchecked((short)((data[offset + high] << 8) | data[offset + low])),
            _ => 0
        };
    }

    /// <summary>
    /// The controller could not be read.
    /// </summary>
    internal class IOException(string message) : System.IO.IOException($"ACPI embedded controller I/O error: {message}");

    /// <summary>
    /// The controller did not take or deliver a byte in time.
    /// </summary>
    internal sealed class TimeoutIOException() : IOException("the controller stays busy");
}
