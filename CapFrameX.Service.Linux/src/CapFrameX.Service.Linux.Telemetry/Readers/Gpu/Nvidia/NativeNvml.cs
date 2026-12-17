using System.Runtime.InteropServices;
using System.Text;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

/// <summary>Loads <c>libnvidia-ml.so.1</c> with the dynamic loader.</summary>
/// <remarks>
/// The versioned name is the one the driver's package installs for programs to load; the plain
/// <c>libnvidia-ml.so</c> belongs to the development package and is often missing. Loading it
/// runs no code that touches a card - that is <see cref="INvmlLibrary.Initialize"/>.
/// </remarks>
internal sealed class NativeNvmlLoader : INvmlLoader
{
    /// <summary>The library's name.</summary>
    public const string LibraryName = "libnvidia-ml.so.1";

    /// <inheritdoc />
    public INvmlLibrary? TryLoad(out string? failure)
    {
        try
        {
            if (!NativeLibrary.TryLoad(LibraryName, out var handle))
            {
                failure = $"{LibraryName} was not found";
                return null;
            }

            var library = new NativeNvml(handle);

            if (!library.IsUsable)
            {
                library.Dispose();
                failure = $"{LibraryName} lacks the functions this reader starts with";
                return null;
            }

            failure = null;
            return library;
        }
        catch (Exception exception)
        {
            failure = $"{LibraryName} could not be loaded: {exception.Message}";
            return null;
        }
    }
}

/// <summary>NVML as the dynamic loader loaded it: every function is looked up by name and called through its address.</summary>
/// <remarks>
/// The signatures are those of <c>nvml.h</c>. No function is linked: a library that lacks one
/// leaves its address empty, and the member answers <see cref="NvmlStatus.FunctionNotFound"/>.
/// </remarks>
internal sealed unsafe class NativeNvml : INvmlLibrary
{
    // nvmlTemperature_t, version 1: sizeof in the low bytes, the version in the highest.
    private const uint TemperatureVersion1 = 12 | (1u << 24);

    // nvmlMemory_v2_t, version 2: 40 bytes.
    private const uint MemoryVersion2 = 40 | (2u << 24);

    // NVML_GPU_UTILIZATION_SAMPLES of nvmlSamplingType_t.
    private const int GpuUtilizationSamples = 1;

    private readonly delegate* unmanaged[Cdecl]<int> _init;
    private readonly delegate* unmanaged[Cdecl]<int> _shutdown;
    private readonly delegate* unmanaged[Cdecl]<byte*, uint, int> _driverVersion;
    private readonly delegate* unmanaged[Cdecl]<int, byte*> _errorString;
    private readonly delegate* unmanaged[Cdecl]<byte*, nint*, int> _deviceByPciBusId;
    private readonly delegate* unmanaged[Cdecl]<nint, int, uint*, int> _temperature;
    private readonly delegate* unmanaged[Cdecl]<nint, TemperatureQuery*, int> _temperatureV;
    private readonly delegate* unmanaged[Cdecl]<nint, uint*, int> _powerUsage;
    private readonly delegate* unmanaged[Cdecl]<nint, uint*, int> _enforcedPowerLimit;
    private readonly delegate* unmanaged[Cdecl]<nint, UtilizationRates*, int> _utilization;
    private readonly delegate* unmanaged[Cdecl]<nint, MemoryInfo*, int> _memory;
    private readonly delegate* unmanaged[Cdecl]<nint, MemoryInfoV2*, int> _memoryV2;
    private readonly delegate* unmanaged[Cdecl]<nint, int, uint*, int> _clock;
    private readonly delegate* unmanaged[Cdecl]<nint, ulong*, int> _clockReasons;
    private readonly delegate* unmanaged[Cdecl]<nint, uint*, uint*, int> _encoder;
    private readonly delegate* unmanaged[Cdecl]<nint, uint*, uint*, int> _decoder;
    private readonly delegate* unmanaged[Cdecl]<nint, uint*, int> _fanCount;
    private readonly delegate* unmanaged[Cdecl]<nint, uint, uint*, int> _fanSpeed;
    private readonly delegate* unmanaged[Cdecl]<nint, int, ulong, int*, uint*, Sample*, int> _samples;

    private nint _library;

    /// <summary>Looks the functions up in a loaded library, which this object then owns.</summary>
    public NativeNvml(nint library)
    {
        _library = library;

        _init = (delegate* unmanaged[Cdecl]<int>)Export("nvmlInit_v2");
        _shutdown = (delegate* unmanaged[Cdecl]<int>)Export("nvmlShutdown");
        _driverVersion = (delegate* unmanaged[Cdecl]<byte*, uint, int>)Export("nvmlSystemGetDriverVersion");
        _errorString = (delegate* unmanaged[Cdecl]<int, byte*>)Export("nvmlErrorString");
        _deviceByPciBusId = (delegate* unmanaged[Cdecl]<byte*, nint*, int>)Export("nvmlDeviceGetHandleByPciBusId_v2");
        _temperature = (delegate* unmanaged[Cdecl]<nint, int, uint*, int>)Export("nvmlDeviceGetTemperature");
        _temperatureV = (delegate* unmanaged[Cdecl]<nint, TemperatureQuery*, int>)Export("nvmlDeviceGetTemperatureV");
        _powerUsage = (delegate* unmanaged[Cdecl]<nint, uint*, int>)Export("nvmlDeviceGetPowerUsage");
        _enforcedPowerLimit = (delegate* unmanaged[Cdecl]<nint, uint*, int>)Export("nvmlDeviceGetEnforcedPowerLimit");
        _utilization = (delegate* unmanaged[Cdecl]<nint, UtilizationRates*, int>)Export("nvmlDeviceGetUtilizationRates");
        _memory = (delegate* unmanaged[Cdecl]<nint, MemoryInfo*, int>)Export("nvmlDeviceGetMemoryInfo");
        _memoryV2 = (delegate* unmanaged[Cdecl]<nint, MemoryInfoV2*, int>)Export("nvmlDeviceGetMemoryInfo_v2");
        _clock = (delegate* unmanaged[Cdecl]<nint, int, uint*, int>)Export("nvmlDeviceGetClockInfo");

        // Renamed in the 535 branch; the older name stays exported beside the new one.
        _clockReasons = (delegate* unmanaged[Cdecl]<nint, ulong*, int>)Export("nvmlDeviceGetCurrentClocksEventReasons");

        if (_clockReasons is null)
        {
            _clockReasons = (delegate* unmanaged[Cdecl]<nint, ulong*, int>)Export("nvmlDeviceGetCurrentClocksThrottleReasons");
        }

        _encoder = (delegate* unmanaged[Cdecl]<nint, uint*, uint*, int>)Export("nvmlDeviceGetEncoderUtilization");
        _decoder = (delegate* unmanaged[Cdecl]<nint, uint*, uint*, int>)Export("nvmlDeviceGetDecoderUtilization");
        _fanCount = (delegate* unmanaged[Cdecl]<nint, uint*, int>)Export("nvmlDeviceGetNumFans");
        _fanSpeed = (delegate* unmanaged[Cdecl]<nint, uint, uint*, int>)Export("nvmlDeviceGetFanSpeed_v2");
        _samples = (delegate* unmanaged[Cdecl]<nint, int, ulong, int*, uint*, Sample*, int>)Export("nvmlDeviceGetSamples");
    }

    /// <summary>Whether the library has what nothing works without: connecting and finding a card.</summary>
    public bool IsUsable => _init is not null && _shutdown is not null && _deviceByPciBusId is not null;

    /// <inheritdoc />
    public int Initialize() => _init is null ? NvmlStatus.FunctionNotFound : _init();

    /// <inheritdoc />
    public int Shutdown() => _shutdown is null ? NvmlStatus.FunctionNotFound : _shutdown();

    /// <inheritdoc />
    public string? DriverVersion()
    {
        if (_driverVersion is null)
        {
            return null;
        }

        const int Length = 80;
        var text = stackalloc byte[Length];

        return _driverVersion(text, Length) == NvmlStatus.Success ? Marshal.PtrToStringUTF8((nint)text) : null;
    }

    /// <inheritdoc />
    public string Describe(int status)
    {
        if (_errorString is not null && _errorString(status) is var text && text is not null)
        {
            return Marshal.PtrToStringUTF8((nint)text) ?? Number(status);
        }

        return Number(status);

        static string Number(int status) => $"NVML error {status.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    }

    /// <inheritdoc />
    public int Device(string pciAddress, out nint device)
    {
        device = 0;

        if (_deviceByPciBusId is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        var text = Encoding.ASCII.GetBytes(pciAddress + '\0');

        fixed (byte* address = text)
        fixed (nint* found = &device)
        {
            return _deviceByPciBusId(address, found);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>nvmlDeviceGetTemperature</c>, which the 570 branch declared deprecated in favour of
    /// <c>nvmlDeviceGetTemperatureV</c>; both answered on driver 595. The newer one is asked when
    /// the older is gone.
    /// </remarks>
    public int Temperature(nint device, out uint celsius)
    {
        celsius = 0;

        if (_temperature is not null)
        {
            fixed (uint* value = &celsius)
            {
                return _temperature(device, 0, value);
            }
        }

        if (_temperatureV is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        var query = new TemperatureQuery { Version = TemperatureVersion1, SensorType = 0 };
        var status = _temperatureV(device, &query);

        if (status == NvmlStatus.Success && query.Temperature >= 0)
        {
            celsius = (uint)query.Temperature;
        }

        return status;
    }

    /// <inheritdoc />
    public int PowerUsage(nint device, out uint milliwatts) => Number(_powerUsage, device, out milliwatts);

    /// <inheritdoc />
    public int EnforcedPowerLimit(nint device, out uint milliwatts) => Number(_enforcedPowerLimit, device, out milliwatts);

    /// <inheritdoc />
    public int Utilization(nint device, out uint gpu, out uint memory)
    {
        gpu = 0;
        memory = 0;

        if (_utilization is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        UtilizationRates rates;
        var status = _utilization(device, &rates);

        if (status == NvmlStatus.Success)
        {
            gpu = rates.Gpu;
            memory = rates.Memory;
        }

        return status;
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>nvmlDeviceGetMemoryInfo_v2</c> where the library has it. The first version counts what
    /// the driver reserves for itself as used - 349 MiB on the card this was read on, where
    /// nothing ran and <c>nvidia-smi</c> said 3 MiB - and the second tells the two apart.
    /// </remarks>
    public int Memory(nint device, out ulong total, out ulong used, out ulong free)
    {
        total = 0;
        used = 0;
        free = 0;

        if (_memoryV2 is not null)
        {
            var second = new MemoryInfoV2 { Version = MemoryVersion2 };

            if (_memoryV2(device, &second) == NvmlStatus.Success)
            {
                total = second.Total;
                used = second.Used;
                free = second.Free;

                return NvmlStatus.Success;
            }
        }

        if (_memory is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        MemoryInfo info;
        var status = _memory(device, &info);

        if (status == NvmlStatus.Success)
        {
            total = info.Total;
            used = info.Used;
            free = info.Free;
        }

        return status;
    }

    /// <inheritdoc />
    public int Clock(nint device, NvmlClock clock, out uint megahertz)
    {
        megahertz = 0;

        if (_clock is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        fixed (uint* value = &megahertz)
        {
            return _clock(device, (int)clock, value);
        }
    }

    /// <inheritdoc />
    public int ClockReasons(nint device, out ulong reasons)
    {
        reasons = 0;

        if (_clockReasons is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        fixed (ulong* value = &reasons)
        {
            return _clockReasons(device, value);
        }
    }

    /// <inheritdoc />
    public int EncoderUtilization(nint device, out uint percent) => Sampled(_encoder, device, out percent);

    /// <inheritdoc />
    public int DecoderUtilization(nint device, out uint percent) => Sampled(_decoder, device, out percent);

    /// <inheritdoc />
    public int FanCount(nint device, out uint count) => Number(_fanCount, device, out count);

    /// <inheritdoc />
    public int FanSpeed(nint device, uint fan, out uint percent)
    {
        percent = 0;

        if (_fanSpeed is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        fixed (uint* value = &percent)
        {
            return _fanSpeed(device, fan, value);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Asked twice: without a buffer for how many samples the driver keeps, then for them, with room
    /// for a few more that may come in between.
    /// </remarks>
    public int UtilizationSampleTimes(nint device, out ulong[] microseconds)
    {
        microseconds = [];

        if (_samples is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        int valueType;
        uint count = 0;
        var status = _samples(device, GpuUtilizationSamples, 0, &valueType, &count, null);

        if (status != NvmlStatus.Success)
        {
            return status;
        }

        if (count == 0)
        {
            return NvmlStatus.NotFound;
        }

        count += 16;
        var buffer = new Sample[count];

        fixed (Sample* samples = buffer)
        {
            status = _samples(device, GpuUtilizationSamples, 0, &valueType, &count, samples);
        }

        if (status == NvmlStatus.Success)
        {
            microseconds = [.. buffer.Take((int)Math.Min(count, (uint)buffer.Length)).Select(sample => sample.TimeStamp).Order()];
        }

        return status;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_library != 0)
        {
            NativeLibrary.Free(_library);
            _library = 0;
        }
    }

    private static int Number(delegate* unmanaged[Cdecl]<nint, uint*, int> function, nint device, out uint number)
    {
        number = 0;

        if (function is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        fixed (uint* value = &number)
        {
            return function(device, value);
        }
    }

    // The encoder and the decoder answer with the load and the period it was measured over.
    private static int Sampled(delegate* unmanaged[Cdecl]<nint, uint*, uint*, int> function, nint device, out uint percent)
    {
        percent = 0;

        if (function is null)
        {
            return NvmlStatus.FunctionNotFound;
        }

        uint period;

        fixed (uint* value = &percent)
        {
            return function(device, value, &period);
        }
    }

    private nint Export(string name) => NativeLibrary.TryGetExport(_library, name, out var address) ? address : 0;

    /// <summary><c>nvmlUtilization_t</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct UtilizationRates
    {
        public uint Gpu;
        public uint Memory;
    }

    /// <summary><c>nvmlMemory_t</c>: bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    /// <summary><c>nvmlMemory_v2_t</c>: bytes, with what the driver reserves counted apart.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfoV2
    {
        public uint Version;
        public ulong Total;
        public ulong Reserved;
        public ulong Free;
        public ulong Used;
    }

    /// <summary><c>nvmlSample_t</c>: when, in microseconds since the Unix epoch, and the value, a union of eight bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Sample
    {
        public ulong TimeStamp;
        public ulong Value;
    }

    /// <summary><c>nvmlTemperature_t</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct TemperatureQuery
    {
        public uint Version;
        public int SensorType;
        public int Temperature;
    }
}
