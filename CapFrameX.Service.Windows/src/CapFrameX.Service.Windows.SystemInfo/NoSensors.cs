#nullable enable

// The one interface 1.9's SystemInfo asks for names of hardware, with the members it uses. In the service the names come
// from the sensors' catalogue (SystemInformation), so nobody is asked here.
namespace CapFrameX.Contracts.Sensor
{
    /// <summary>What 1.9's class asks its sensors.</summary>
    public interface ISensorService
    {
        /// <summary>The processor's name.</summary>
        string GetCpuName();

        /// <summary>The graphics card's name.</summary>
        string GetGpuName();

        /// <summary>Who made the memory modules.</summary>
        IReadOnlyList<string> GetMemoryManufacturers();

        /// <summary>Completed when the graphics card may be asked for.</summary>
        TaskCompletionSource<bool>? SensorServiceCompletionSource { get; }

        /// <summary>The graphics card selected in the settings.</summary>
        SelectedGpu? GetSelectedGpu();
    }
}

namespace CapFrameX.Service.Windows.SystemInfo
{
    /// <summary>Knows nothing, in the words of 1.9, which then asks Windows.</summary>
    internal sealed class NoSensors : global::CapFrameX.Contracts.Sensor.ISensorService
    {
        public string GetCpuName() => "Unknown";

        public string GetGpuName() => "Unknown";

        public IReadOnlyList<string> GetMemoryManufacturers() => [];

        /// <summary>Never: the service has no such selection, and without one every card counts and no integrated GPU.</summary>
        public TaskCompletionSource<bool>? SensorServiceCompletionSource => null;

        public global::CapFrameX.Contracts.Sensor.SelectedGpu? GetSelectedGpu() => null;
    }
}
