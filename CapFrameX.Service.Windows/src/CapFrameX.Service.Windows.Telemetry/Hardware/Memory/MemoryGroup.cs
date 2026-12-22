// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BlackSharp.Hardware.Abstractions.Logging;
using BlackSharp.Hardware.Memory.Hardware;
using BlackSharp.Hardware.Memory.Provider;
using BlackSharp.Hardware.Memory.Reading;
using CapFrameX.Service.Monitoring.Contracts;
using CapFrameX.Service.Monitoring.PawnIo.Memory;
using Serilog;
using BlackSharpLogLevel = BlackSharp.Core.Logging.LogLevel;

namespace CapFrameX.Service.Monitoring.Hardware.Memory;

/// <summary>
/// Virtual and total memory, and one <see cref="DimmMemory"/> per module whose SPD BlackSharp.Hardware.Memory
/// reads through the PawnIO SMBus modules. Discovery reads every module's SPD once; afterwards only the
/// temperatures are read, one SMBus word per module and refresh interval (<see cref="DimmTemperatureReader"/>).
/// </summary>
internal class MemoryGroup : IGroup, IHardwareChanged
{
    private readonly object _lock = new();
    private readonly ISensorConfig _sensorConfig;
    private readonly PawnIoMemoryModuleSet _modules;
    private readonly PawnIoMemorySMBusTransport _transport;
    private readonly MemoryHardwareProvider _provider;
    private List<Hardware> _hardware = [];

    private CancellationTokenSource _cancellationTokenSource;
    private Exception _lastException;
    private bool _disposed;

    static MemoryGroup()
    {
        // The library writes errors to %LOCALAPPDATA%\BlackSharp\Logs by default. CapFrameX logs the
        // discovery itself, so nothing is written outside its own log folder.
        try
        {
            HardwareAssemblyLogging.SetLogLevel(BlackSharpLogLevel.Disabled);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Memory: the BlackSharp log could not be switched off");
        }
    }

    public MemoryGroup(ISettings settings, ISensorConfig sensorConfig = null)
    {
        _sensorConfig = sensorConfig;

        _hardware.Add(new VirtualMemory(settings));
        _hardware.Add(new TotalMemory(settings));

        try
        {
            _modules = new PawnIoMemoryModuleSet();
            _transport = new PawnIoMemorySMBusTransport(_modules.Modules);

            if (_transport.Controllers.Count == 0)
            {
                Log.Information("Memory: no SMBus controller for the DIMMs (PawnIO modules loaded: {Modules})", _modules.Modules.Count);
                return;
            }

            _provider = CreateProvider(_transport);
        }
        catch (Exception ex)
        {
            _lastException = ex;
            Log.Warning(ex, "Memory: the SMBus access for the DIMMs could not be set up");
            return;
        }

        if (!TryAddDimms(settings))
            StartRetryTask(settings);
    }

    public event HardwareEventHandler HardwareAdded;
    // DIMMs are only ever added, by the retry task; none is removed while the group lives.
    public event HardwareEventHandler HardwareRemoved { add { } remove { } }

    public IReadOnlyList<IHardware> Hardware => _hardware;

    public string GetReport()
    {
        StringBuilder report = new();
        report.AppendLine("Memory Report:");
        if (_lastException != null)
        {
            report.AppendLine($"Error while detecting memory: {_lastException.Message}");
        }

        if (_transport != null)
        {
            report.AppendLine($"SMBus controllers: {string.Join(", ", _transport.Controllers.Select(controller => controller.Name))}");
            report.AppendLine();
        }

        foreach (Hardware hardware in _hardware)
        {
            report.AppendLine($"{hardware.Name} ({hardware.Identifier}):");
            report.AppendLine();
            foreach (ISensor sensor in hardware.Sensors)
            {
                report.AppendLine($"{sensor.Name}: {sensor.Value?.ToString() ?? "No value"}");
            }
        }

        return report.ToString();
    }

    public void Close()
    {
        _cancellationTokenSource?.Cancel();
        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = null;

        lock (_lock)
        {
            foreach (Hardware ram in _hardware)
                ram.Close();

            _hardware = [];
            _disposed = true;

            _modules?.Dispose();
        }
    }

    /// <summary>
    /// The discovery of the DIMMs on the PawnIO transport, as the group runs it.
    /// </summary>
    internal static MemoryHardwareProvider CreateProvider(PawnIoMemorySMBusTransport transport)
    {
        return new MemoryHardwareProvider(transport, new MemoryHardwareProviderOptions
        {
            IncludeSystemMemoryHardware = false,
            IncludeMemoryControllerHardware = false,
            ReaderOptions = new MemoryReaderOptions
            {
                // PMIC telemetry needs writes to select the ADC channels, and its sensors are not shown.
                PMICTelemetryAccessMode = MemoryPMICTelemetryAccessMode.Disabled,
                // DimmMemory reads the temperatures itself, the first one with the first poll.
                ReadVolatileData = false,
            },
        });
    }

    /// <summary>
    /// Discovers the DIMMs and selects SPD page 0 again on every controller with DDR4 modules. Their
    /// EEPROMs share one page, the library ends every SPD read on page 1, and the page stays selected until
    /// the next power cycle: another program that reads the SPD without selecting a page would read the
    /// upper half.
    /// </summary>
    internal static IReadOnlyList<MemoryHardware> Discover(MemoryHardwareProvider provider, PawnIoMemorySMBusTransport transport)
    {
        IReadOnlyList<MemoryHardware> modules = provider.DiscoverMemoryHardware();

        foreach (uint controller in modules.Where(module => module.Snapshot.MemoryType == BlackSharp.Hardware.Memory.Enums.MemoryType.DDR4)
                                           .Select(module => module.Snapshot.Location.SMBusControllerIndex)
                                           .Distinct())
        {
            if (!transport.SelectFirstSpdPage(controller, out var error))
                Log.Warning("Memory: could not select SPD page 0 on controller {Controller} again ({Error})", controller, error);
        }

        return modules;
    }

    private bool TryAddDimms(ISettings settings)
    {
        try
        {
            lock (_lock)
            {
                if (_disposed)
                    return false;

                IReadOnlyList<MemoryHardware> modules = Discover(_provider, _transport);

                if (modules.Count == 0)
                    return false;

                AddDimms(modules, settings);
                return true;
            }
        }
        catch (Exception ex)
        {
            _lastException = ex;
            Log.Warning(ex, "Memory: the DIMM detection failed");
        }

        return false;
    }

    private void StartRetryTask(ISettings settings)
    {
        _cancellationTokenSource = new CancellationTokenSource();
        CancellationToken token = _cancellationTokenSource.Token;

        Task.Run(async () =>
        {
            int retryRemaining = 5;

            while (!token.IsCancellationRequested && --retryRemaining > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(2.5), token).ConfigureAwait(false);

                if (TryAddDimms(settings))
                    return;
            }

            Log.Information("Memory: no DIMM found on the SMBus controllers {Controllers}", string.Join(", ", _transport.Controllers.Select(controller => controller.Name)));
        }, token);
    }

    private void AddDimms(IReadOnlyList<MemoryHardware> modules, ISettings settings)
    {
        List<Hardware> additions = [];

        for (int moduleIndex = 0; moduleIndex < modules.Count; moduleIndex++)
        {
            MemoryHardware module = modules[moduleIndex];

            // Spread the modules' temperature reads evenly over the refresh interval, so one poll never
            // waits for more than one module.
            TimeSpan temperatureRefreshPhase = TimeSpan.FromTicks(DimmMemory.TemperatureRefreshInterval.Ticks * moduleIndex / modules.Count);

            DimmTemperatureReader temperatureReader = DimmTemperatureReader.Create(_transport, module.Snapshot);
            additions.Add(new DimmMemory(module, temperatureReader, temperatureRefreshPhase, settings, _sensorConfig));

            Log.Information("Memory: {Type} DIMM in slot {Slot} on {Controller} at 0x{Address:X2}: {Manufacturer} {PartNumber}, {Capacity} GB, thermal sensor {ThermalSensor}",
                module.Snapshot.MemoryType,
                module.Snapshot.Location.SlotIndex,
                _transport.Controllers.ElementAtOrDefault((int)module.Snapshot.Location.SMBusControllerIndex)?.Name,
                module.Snapshot.Location.SPDAddress,
                module.Manufacturer,
                module.Model,
                module.Snapshot.StaticData.CapacityGB,
                temperatureReader != null ? "read" : module.Snapshot.Location.HasThermalSensor == true ? "disabled" : "absent");
        }

        _hardware = [.. _hardware, .. additions];
        additions.ForEach(hardware => HardwareAdded?.Invoke(hardware));
    }
}
