#nullable enable

using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.SystemInfo;

// What 1.9's tools ask of 1.9's program, under the names they know it by. Each has the members they use and no other.

namespace CapFrameX.Contracts.Configuration
{
    /// <summary>The settings the analysis tools read.</summary>
    public interface IAppConfiguration
    {
        bool UseDisplayChangeMetrics { get; }

        int FpsValuesRoundingDigits { get; }
    }

    /// <param name="analysis">The live options of the analysis.</param>
    internal sealed class AnalysisConfiguration(AnalysisSettings analysis) : IAppConfiguration
    {
        /// <summary>The service analyses presents; a tool can be asked for display changes.</summary>
        public bool UseDisplayChangeMetrics => false;

        public int FpsValuesRoundingDigits => analysis.FpsValuesRoundingDigits;
    }
}

namespace CapFrameX.Contracts.Data
{
    /// <summary>The PC as it is now.</summary>
    public interface ISystemInfo
    {
        void SetSystemInfosStatus();

        string? GetProcessorName();

        string? GetGraphicCardName();

        string? GetSystemRAMInfoName();

        string? GetMotherboardName();

        string? GetOSVersion();
    }

    /// <param name="system">Describes the PC.</param>
    internal sealed class SystemInfoOfService(SystemInformation system) : ISystemInfo
    {
        // The first question is what has it read; it takes a moment.
        public void SetSystemInfosStatus() => system.LookAsync().GetAwaiter().GetResult();

        public string? GetProcessorName() => system.Now().Processor;

        public string? GetGraphicCardName() => system.Now().GraphicsCard;

        public string? GetSystemRAMInfoName() => system.Now().Memory;

        public string? GetMotherboardName() => system.Now().Mainboard;

        public string? GetOSVersion() => system.Now().OperatingSystem;
    }
}
