namespace CapFrameX.Service.Linux.Telemetry.Sensors;

/// <summary>
/// How often the slow kinds of hardware are read, whatever the interval the sensors are asked at.
/// </summary>
/// <remarks>
/// <para>
/// Most of what the kernel publishes costs microseconds to read: the processor's times, clocks and
/// temperatures, memory, a graphics card's own files. A few sources do not, and on the machine
/// this was measured on (a ThinkPad P16, kernel 7.2, 2026-12-17) one read took: a fan behind the
/// embedded controller 3.2 and 4.9 ms, the ACPI thermal zone 2.2 ms, a memory module's temperature
/// on the I2C bus 1.3 ms, an NVMe drive's temperature 0.13 to 0.5 ms with single reads of 22 ms -
/// a command to the drive, which also keeps it from its low-power states. Read with everything
/// else four times a second they made one pass 45 ms long. None of these values changes faster
/// than once in a few seconds.
/// </para>
/// <para>
/// So a sensor of such hardware is read at most once per interval and repeats its value in
/// between; its <c>MinInterval</c> in the catalogue says so.
/// </para>
/// </remarks>
internal static class ReadIntervals
{
    /// <summary>Chips on a slow bus or behind firmware: Super-I/O, embedded controllers, ACPI, network adapters.</summary>
    public static readonly TimeSpan Board = TimeSpan.FromSeconds(2);

    /// <summary>Temperature sensors of memory modules, on the I2C bus.</summary>
    public static readonly TimeSpan MemoryModule = TimeSpan.FromSeconds(5);

    /// <summary>An NVMe drive: one command to the drive per read.</summary>
    public static readonly TimeSpan NvmeDrive = TimeSpan.FromSeconds(10);

    /// <summary>A SATA drive through <c>drivetemp</c>, whose read can keep a disk from spinning down.</summary>
    public static readonly TimeSpan SataDrive = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The processor's temperatures. A core's temperature is in a register of that core, so
    /// reading it sends the core an interrupt and wakes it when it sleeps: 0.14 ms per core on the
    /// measured machine, 1.9 ms for a processor's thirteen, against 0.009 ms from a core that is
    /// awake. Older kernels kept each value for a second themselves.
    /// </summary>
    public static readonly TimeSpan CpuTemperature = TimeSpan.FromSeconds(1);

    /// <summary>A battery: the ACPI driver keeps its own readings for a second.</summary>
    public static readonly TimeSpan Battery = TimeSpan.FromSeconds(1);

    /// <summary>The interval for a hwmon chip that neither the processor nor a graphics card took.</summary>
    public static TimeSpan ForChip(HardwareClass hardwareClass, string chipName) => hardwareClass switch
    {
        HardwareClass.Storage => chipName == "drivetemp" ? SataDrive : NvmeDrive,
        HardwareClass.Memory => MemoryModule,
        HardwareClass.Battery => Battery,
        _ => Board,
    };
}
