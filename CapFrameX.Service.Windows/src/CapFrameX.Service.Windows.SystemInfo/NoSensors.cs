#nullable enable

// The one interface 1.9's SystemInfo asks for names of hardware, with the three members it uses. In the service the names come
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
    }
}
