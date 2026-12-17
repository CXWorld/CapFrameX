using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// NVIDIA cards on NVIDIA's own kernel driver, proprietary or open, read through NVML, and through
/// NVAPI for what NVML does not report.
/// </summary>
/// <remarks>
/// <para>
/// The driver registers no hwmon chip and adds no telemetry to the device's directory; what it
/// measures goes through its user-space library (<see cref="INvmlLibrary"/>). The card is still
/// found as every other, under <c>/sys/class/drm</c>, and NVML is asked for the card at its PCI
/// address, so two cards stay two devices and keep their ids.
/// </para>
/// <para>
/// The names are NvidiaGpu's on Windows: "GPU Core" for temperature, load and clock, "GPU Memory
/// Controller" and "GPU Video Engine" for the other loads, "GPU Power", "GPU Memory" for the
/// memory clock and the share of memory in use, "GPU Power Limit" and "GPU Thermal Limit" for the
/// reasons the clocks are held down - 1 while one applies. Memory in use is "GPU Memory
/// Dedicated" and its size "GPU Memory Total", as for an AMD card here: the names the shared
/// report reads. A fan's duty in percent is NVML's control.
/// </para>
/// <para>
/// NVAPI (<see cref="INvapiLibrary"/>) adds, under the Windows reader's names and numbers, "GPU Hot
/// Spot" (thermal sensor 1), "GPU Voltage", "GPU Voltage Limit" (the third limit, beside NVML's two),
/// "GPU Bus" (the bus interface's load), each fan's speed in revolutions ("GPU Fan", or "GPU Fan 1",
/// "GPU Fan 2" for several) and the power topology's "GPU Power" and "GPU Board Power" as loads in
/// percent of the design power. NVML stays the source of everything both report. Not read: the
/// memory junction, whose thermal sensor differs by generation and was not identified on a card
/// running Linux. A machine without NVAPI, or a card whose driver answers one of its functions
/// differently, lacks those sensors and nothing else, and the reader's statuses
/// (<see cref="TelemetryReaders.GpuNvapi"/>) say why.
/// </para>
/// <para>
/// Discovering the hardware loads the libraries and asks an awake card what it supports. A sleeping
/// card is left asleep and offered with the usual readings (<see cref="NvidiaCapabilities.Usual"/>,
/// <see cref="NvapiCapabilities.Usual"/>), which have no value until something wakes it; a later
/// discovery then lists what it really has. Not read: PCIe throughput, which takes NVML 20 ms per
/// direction to measure, and what a single process uses.
/// </para>
/// <para>
/// A machine without NVML - the open-source <c>nouveau</c> driver has its own reader, so this is a
/// broken installation - gets the reason instead of sensors.
/// </para>
/// </remarks>
internal sealed class NvidiaGpuDriver : IGpuDriver
{
    // The names the Windows reader tells the cards without a hot spot by.
    private const string Blackwell = "NVIDIA GeForce RTX 50";

    /// <inheritdoc />
    public bool Handles(GpuCard card) => card.Driver == "nvidia";

    /// <inheritdoc />
    public string? Discover(GpuCard card, HardwareInfo hardware, DiscoveryContext context)
    {
        if (context.Nvidia.Load(out var failure) is null)
        {
            return MissingLibrary(hardware.Name, failure);
        }

        var nvidia = context.Nvidia.Card(card.Address);

        nvidia.Bind(card.DevicePath);

        // Connects and asks what the card supports if it is awake anyway; never wakes it.
        if (nvidia.State(context.NewPass()) == NvidiaCardState.Failed)
        {
            return $"{hardware.Name} has no sensors here: {nvidia.Failure}";
        }

        var has = nvidia.Capabilities ?? NvidiaCapabilities.Usual;
        var nvapi = Nvapi(card, hardware, context, nvidia);

        if (has.Temperature)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Temperature, 0, "GPU Core", nvidia.Temperature));
        }

        // Sensor 1 is the hot spot on every card the Windows reader reads, except the GeForce RTX
        // 50 series, where NVIDIA dropped the hot spot and sensor 1 is the core.
        if (nvapi?.HasThermalSensor(1) == true)
        {
            if (hardware.Name.StartsWith(Blackwell, StringComparison.OrdinalIgnoreCase))
            {
                context.ReportUnavailable(
                    TelemetryReaders.GpuNvapi,
                    $"{hardware.Name} GPU Hot Spot",
                    "The GeForce RTX 50 series reports no hot spot: its second thermal sensor is the core, as the Windows reader takes it.",
                    card.HardwareId);
            }
            else
            {
                context.Add(LinuxSensor.Create(hardware, SensorKind.Temperature, 1, "GPU Hot Spot", pass => nvidia.ThermalSensor(pass, 1)));
            }
        }

        if (has.Utilization)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 0, "GPU Core", nvidia.CoreLoad));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 1, "GPU Memory Controller", nvidia.MemoryControllerLoad));
        }

        if (has.VideoEngine)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 2, "GPU Video Engine", nvidia.VideoEngineLoad));
        }

        if (has.Memory)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 3, "GPU Memory", pass =>
                nvidia.Memory(pass) is { Total: > 0 } memory ? Numbers.Round(memory.Used * 100d / memory.Total, 1) : null));
        }

        if (nvapi?.BusLoad == true)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 4, "GPU Bus", nvidia.BusLoad));
        }

        // Shares of the design power, which Windows lists as loads; the watts stay NVML's.
        if (nvapi?.PowerDomains.Contains(NvapiPowerDomain.Gpu) == true)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 5, "GPU Power", pass => nvidia.PowerShare(pass, NvapiPowerDomain.Gpu)));
        }

        if (nvapi?.PowerDomains.Contains(NvapiPowerDomain.Board) == true)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 6, "GPU Board Power", pass => nvidia.PowerShare(pass, NvapiPowerDomain.Board)));
        }

        if (has.CoreClock)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Clock, 0, "GPU Core", pass => nvidia.Clock(pass, NvmlClock.Graphics)));
        }

        if (has.MemoryClock)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Clock, 1, "GPU Memory", pass => nvidia.Clock(pass, NvmlClock.Memory)));
        }

        if (has.Power)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Power, 0, "GPU Power", nvidia.Power));
        }

        if (nvapi?.Voltage == true)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Voltage, 0, "GPU Voltage", nvidia.Voltage));
        }

        // Speeds in revolutions, named as the Windows reader names them; NVML's duty cycles below
        // stay the controls.
        var fans = nvapi is null ? 0 : nvapi.Coolers.Count > 0 ? nvapi.Coolers.Count : nvapi.Tachometer ? 1 : 0;

        for (var fan = 0; fan < fans; fan++)
        {
            var place = fan;

            context.Add(LinuxSensor.Create(
                hardware,
                SensorKind.Fan,
                fan,
                fans == 1 ? "GPU Fan" : $"GPU Fan {(fan + 1).ToString(CultureInfo.InvariantCulture)}",
                pass => nvidia.FanRpm(pass, place)));
        }

        for (var fan = 0; fan < has.Fans; fan++)
        {
            var number = (uint)fan;

            context.Add(LinuxSensor.Create(
                hardware,
                SensorKind.Control,
                fan,
                fan == 0 ? "GPU Fan" : $"GPU Fan #{(fan + 1).ToString(CultureInfo.InvariantCulture)}",
                pass => nvidia.FanSpeed(pass, number)));
        }

        if (has.Memory)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Data, 0, "GPU Memory Dedicated", pass => Gigabytes(nvidia.Memory(pass)?.Used)));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Data, 1, "GPU Memory Total", pass => Gigabytes(nvidia.Memory(pass)?.Total)));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Data, 2, "GPU Memory Free", pass => Gigabytes(nvidia.Memory(pass)?.Free)));
        }

        if (has.ClockReasons)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Factor, 0, "GPU Power Limit", pass => nvidia.Limit(pass, NvmlClockReasons.Power)));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Factor, 1, "GPU Thermal Limit", pass => nvidia.Limit(pass, NvmlClockReasons.Thermal)));
        }

        if (nvapi?.PerformanceLimits == true)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Factor, 2, "GPU Voltage Limit", pass => nvidia.PerformanceLimit(pass, NvapiPerformanceLimits.Voltage)));
        }

        return null;
    }

    /// <summary>
    /// Loads NVAPI and, for a card that is awake anyway, asks what it can read; says in the reader's
    /// statuses what it cannot. The sensors are listed for what it answered, or for the usual
    /// answers while the card has slept since the service started.
    /// </summary>
    /// <returns>What to list; <c>null</c> for nothing.</returns>
    private static NvapiCapabilities? Nvapi(GpuCard card, HardwareInfo hardware, DiscoveryContext context, NvidiaCard nvidia)
    {
        if (context.Nvidia.LoadNvapi() is null)
        {
            context.ReportUnavailable(
                TelemetryReaders.GpuNvapi,
                hardware.Name,
                $"NVAPI, which reads what NVML does not report - the hot spot, the core voltage, the voltage limit, the bus load, "
                + $"the fans' speed and the power topology - cannot be used here: {context.Nvidia.NvapiLoadFailure}.",
                card.HardwareId);

            return null;
        }

        nvidia.DiscoverNvapi(context.NewPass());

        if (nvidia.NvapiFailure is { } failure)
        {
            context.ReportUnavailable(TelemetryReaders.GpuNvapi, hardware.Name, failure, card.HardwareId);
            return null;
        }

        var has = nvidia.NvapiCapabilities ?? NvapiCapabilities.Usual;

        context.Report(TelemetryReaders.GpuNvapi, hardware.Name, card.HardwareId);

        foreach (var missing in has.Missing)
        {
            context.ReportUnavailable(TelemetryReaders.GpuNvapi, $"{hardware.Name} {missing.Sensors}", missing.Reason, card.HardwareId);
        }

        return has;
    }

    /// <summary>Why a card on NVIDIA's driver has no sensors when its library cannot be loaded.</summary>
    public static string MissingLibrary(string cardName, string? failure) =>
        $"{cardName} runs on NVIDIA's own driver, which publishes temperature, load, power and memory use only through "
        + $"its library NVML and not through the kernel, and that library cannot be used here: {failure ?? "it is not installed"}. "
        + "So the card has no sensors.";

    private static double? Gigabytes(ulong? bytes) => bytes is { } value ? Numbers.Round(value / Numbers.BytesPerGigabyte, 3) : null;
}
