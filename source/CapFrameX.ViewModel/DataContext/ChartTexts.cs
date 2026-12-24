using CapFrameX.Contracts.Localization;

namespace CapFrameX.ViewModel.DataContext
{
    /// <summary>
    /// Texts of the Analysis charts in the interface language. The plot builders name them in
    /// English, because the web service uses the builders too.
    /// </summary>
    internal static class ChartTexts
    {
        internal static string Translate(string text) => text switch
        {
            "Recording time [s]" => CxLang.T("ComparisonViewModel_RecordingTimeS"),
            "Frametime [ms]" => CxLang.T("ComparisonViewModel_FrameTimeMs2"),
            "Frametime distribution [%]" => CxLang.T("ComparisonViewModel_FrameTimeDistribution"),
            "FPS [1/s]" => CxLang.T("ComparisonViewModel_FPS1S"),
            "Percentage [%]" => CxLang.T("DataViewModel_ChartPercentage"),
            "Frametimes" => CxLang.T("DataView_FrameTimes"),
            "Frametime distribution" => CxLang.T("DataView_FrameTimeDistribution"),
            "GPU-Busy times" => CxLang.T("DataView_GPUBusyTimes"),
            "CPU-Busy times" => CxLang.T("DataView_CPUBusyTimes"),
            "Moving average" => CxLang.T("DataViewModel_ChartMovingAverage"),
            "Stuttering" => CxLang.T("DataView_Stuttering"),
            "Low FPS" => CxLang.T("DataViewModel_ChartLowFps"),
            "Average FPS" => CxLang.T("DataViewModel_ChartAverageFps"),
            "Raw FPS" => CxLang.T("DataViewModel_ChartRawFps"),
            "Display times" => CxLang.T("DataViewModel_ChartDisplayTimes"),
            "GPU load" => CxLang.T("DataView_GPULoad"),
            "Total CPU load" => CxLang.T("DataView_TotalCPULoad"),
            "Max. CPU thread load" => CxLang.T("DataView_MaxCPUThreadLoad"),
            "GPU power limit" => CxLang.T("DataView_GPUPowerLimit"),
            "PC latency" => CxLang.T("DataView_PCLatency"),
            "Animation error" => CxLang.T("DataView_AnimationError"),
            "Scene" => CxLang.T("DataViewModel_ChartScene"),
            _ => text
        };
    }
}
