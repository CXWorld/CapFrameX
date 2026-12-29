using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;

namespace CapFrameX.Overlay
{
    public static class OverlayUtils
    {
        /// <summary>
        /// Position of an entry in the list an overlay template produces. The framerate block always
        /// closes the overlay, and DisplayTime belongs directly beneath the framerate rows — the same
        /// order <see cref="GetOverlayEntryDefaults"/> lays out, so applying a template never moves it
        /// somewhere else than "Reset to default" does.
        /// </summary>
        /// <remarks>
        /// Framerate, Frametime and DisplayTime deliberately get THREE DISTINCT ranks rather than one
        /// shared rank. Callers sort ties by SortKey, which is identical ("0_0_0_0_0") for all CX
        /// entries, so a shared rank would leave the stable sort to inherit whatever order the
        /// incoming list happens to have — and a configuration written before DisplayTime was ranked
        /// here has it sitting at the very TOP of the list. Distinct ranks repair such a list instead
        /// of preserving it.
        /// </remarks>
        public static int GetTemplateSortOrder(IOverlayEntry entry)
        {
            if (entry.Identifier == "Framerate")
                return 80;
            if (entry.Identifier == "Frametime")
                return 81;
            if (entry.Identifier == "DisplayTime")
                return 82;

            // Group entries by type so that sort keys from different hardware
            // namespaces never mix. Within each type group the SortKey (derived
            // from PresentationSortKey) controls the order, regardless of
            // whether the entry is enabled or disabled.

            switch (entry.OverlayEntryType)
            {
                case EOverlayEntryType.CX:
                    // CustomCPU/CustomRAM act as section headers when template-enabled
                    if (entry.Identifier == "CustomCPU")
                        return entry.ShowOnOverlay ? 30 : 10;
                    if (entry.Identifier == "CustomRAM")
                        return entry.ShowOnOverlay ? 50 : 10;
                    return 10;

                case EOverlayEntryType.GPU:
                    return 20;

                case EOverlayEntryType.CPU:
                    return 40;

                case EOverlayEntryType.RAM:
                    return 60;

                case EOverlayEntryType.HDD:
                    return 65;

                case EOverlayEntryType.Mainboard:
                    return 66;

                case EOverlayEntryType.OnlineMetric:
                    return 70;

                default:
                    return 90;
            }
        }

        /// <summary>
        /// Position of an entry type in the default profile and in a list sorted by type. Within a type
        /// the SortKey decides; the sort keys of different types are independent of each other.
        /// </summary>
        public static int GetTypeSortOrder(EOverlayEntryType type) => type switch
        {
            EOverlayEntryType.CX => 1,
            EOverlayEntryType.GPU => 2,
            EOverlayEntryType.CPU => 3,
            EOverlayEntryType.RAM => 4,
            EOverlayEntryType.HDD => 5,
            EOverlayEntryType.Mainboard => 6,
            EOverlayEntryType.OnlineMetric => 7,
            EOverlayEntryType.Undefined => 8,
            _ => 9
        };

        /// <summary>
        /// Orders the entries an overlay template produced: by section (<see cref="GetTemplateSortOrder"/>),
        /// then by SortKey within a section so sort keys from different hardware namespaces never mix.
        /// </summary>
        public static List<IOverlayEntry> SortForTemplate(IEnumerable<IOverlayEntry> entries)
        {
            return entries
                .GroupBy(entry => GetTemplateSortOrder(entry))
                .OrderBy(group => group.Key)
                .SelectMany(group => group.OrderBy(entry => entry.SortKey, AlphanumericComparer.Instance))
                .ToList();
        }

        public static List<OverlayEntryWrapper> GetOverlayEntryDefaults(IAppConfiguration appConfiguration)
        {
            return new List<OverlayEntryWrapper>
                {
					// CX 
					// CaptureServiceStatus
					new OverlayEntryWrapper("CaptureServiceStatus")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = true,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Capture service status",
                        GroupName = "Status:",
                        Value = "Capture service ready...",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

					// HookOverlayStatus
					// State of the in-game hook, mirroring the "Hook:" element in the status bar.
					// Only meaningful while the in-game overlay is the selected renderer, hence the
					// config gate — but the entry stays in the list either way (see
					// OverlayEntryProvider.CONFIG_GATED_ENTRIES), so switching the OSD mode flips it
					// in place instead of making it appear and disappear.
					new OverlayEntryWrapper("HookOverlayStatus")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = appConfiguration.EnableHookOverlay,
                        Description = "Overlay hook status",
                        GroupName = "Hook",
                        Value = "Off",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = appConfiguration.EnableHookOverlay
                    },

                    // Frame generation technology is inferred only from signals the in-game hook
                    // already observes. This item is telemetry-only and never changes routing.
                    new OverlayEntryWrapper("FrameGenerationTechnology")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = appConfiguration.EnableHookOverlay,
                        Description = "Frame generation technology",
                        GroupName = "Frame Generation",
                        Value = "N/A",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = appConfiguration.EnableHookOverlay
                    },

                    // Frame generation activity comes from a telemetry-only channel in the
                    // in-game hook. The native OSD substitutes the live values for these
                    // placeholders; renderer routing never consumes them, while RTSS and the
                    // hook-free renderer deliberately have no source.
                    new OverlayEntryWrapper("FrameGenerationStatus")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = appConfiguration.EnableHookOverlay,
                        Description = "Frame generation status",
                        GroupName = "Frame Generation",
                        Value = "N/A",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = appConfiguration.EnableHookOverlay
                    },

                    // Version of the frame generation the game has switched on, and of the
                    // upscaler it dispatches. CapFrameX reads both from the in-game hook: a
                    // runtime that is only loaded into the game names nothing. RTSS and the
                    // hook-free renderer have no source.
                    new OverlayEntryWrapper("FrameGenerationVersion")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = appConfiguration.EnableHookOverlay,
                        Description = "Frame generation version",
                        GroupName = "Frame Generation",
                        Value = "N/A",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = appConfiguration.EnableHookOverlay
                    },

                    // How many frames reach the display for every frame the game renders while
                    // its frame generation is on ("2x", "3x", "4x"). Measured from what the
                    // in-game hook counts, not read from a setting.
                    new OverlayEntryWrapper("FrameGenerationFactor")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = appConfiguration.EnableHookOverlay,
                        Description = "Frame generation factor",
                        GroupName = "Frame Generation",
                        Value = "N/A",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = appConfiguration.EnableHookOverlay
                    },

                    new OverlayEntryWrapper("UpscalerVersion")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = appConfiguration.EnableHookOverlay,
                        Description = "Upscaler version",
                        GroupName = "Upscaler",
                        Value = "N/A",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = appConfiguration.EnableHookOverlay
                    },

					// CaptureTimer
					new OverlayEntryWrapper("CaptureTimer")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = true,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Capture timer",
                        GroupName = "Status:",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

					// System time
                    new OverlayEntryWrapper("SystemTime")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "System time",
                        GroupName = "Time",
                        Value = "Time",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

					// RunHistory
					new OverlayEntryWrapper("RunHistory")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Run history",
                        GroupName = string.Empty,
                        Value = default,
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

                    // CX CPU usage
					new OverlayEntryWrapper("CxAppCpuUsage")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "CapFrameX CPU Usage (%)",
                        GroupName = "CX CPU",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

					// RTSS
					// Framerate
					new OverlayEntryWrapper("Framerate")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = true,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Framerate",
                        GroupName = "<APP>",
                        Value = 0d,
                        ValueFormat = default,
                        ShowGraph = true,
                        ShowGraphIsEnabled = true,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

					// Frametime
					new OverlayEntryWrapper("Frametime")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = true,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Frametime",
                        GroupName = "<APP>",
                        Value = 0d,
                        ValueFormat = default,
                        ShowGraph = true,
                        ShowGraphIsEnabled = true,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

					// Displaytime (MsBetweenDisplayChange). CX renderers only. The entry stays
					// in the profile while unavailable so renderer switches preserve its options.
					new OverlayEntryWrapper("DisplayTime")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = true,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Displaytime",
                        GroupName = "Displaytime",
                        Value = 0d,
                        ValueFormat = default,
                        ShowGraph = true,
                        ShowGraphIsEnabled = true,
                        Color = string.Empty,
                        // Enabled for any renderer that has a display-time source: the hook-free OSD,
                        // or the in-game hook in PresentMon graph mode. Must match OverlayEntryProvider
                        // renderer gate so it is disabled without being removed from the profile.
                        IsEntryEnabled = appConfiguration.EnableHookFreeOverlay
                            || (appConfiguration.EnableHookOverlay && appConfiguration.HookOverlayUsePresentMonFrametimes)
                    },

                    // Custom CPU
					new OverlayEntryWrapper("CustomCPU")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Custom CPU Name",
                        GroupName = "CPU Info",
                        Value = "CPU",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

                    // Custom GPU
					new OverlayEntryWrapper("CustomGPU")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Custom GPU Name",
                        GroupName = "GPU Info",
                        Value = "GPU",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

                    // Custom Mainboard
					new OverlayEntryWrapper("Mainboard")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Mainboard Name",
                        GroupName = "MB Info",
                        Value = "Mainboard",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

                    // Custom RAM
					new OverlayEntryWrapper("CustomRAM")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Custom RAM Description",
                        GroupName = "RAM Info",
                        Value = "RAM",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

                    // OS
					new OverlayEntryWrapper("OS")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "OS Version",
                        GroupName = "OS",
                        Value = "OS",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

                    new OverlayEntryWrapper("GPUDriver")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "GPU Software Version",
                        GroupName = "GPU Driver",
                        Value = "Not available",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },

                    // Present resolution. RTSS reads its shared memory; the in-game API hook
                    // substitutes the actual swapchain/backbuffer extent. Keep the legacy
                    // identifier because the native renderer uses it for that substitution.
                    new OverlayEntryWrapper("Resolution")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Present Resolution",
                        GroupName = "Present Resolution",
                        Value = "N/A",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = !appConfiguration.EnableHookFreeOverlay
                    },

                    // PC Latency
                    new OverlayEntryWrapper("OnlinePcLatency")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = appConfiguration.UsePcLatency,
                        Description = "PC Latency (ms)",
                        GroupName = "PC Latency",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = appConfiguration.UsePcLatency,
                        SortKey = "1_1"
                    },

                    // Present mode: PresentMon's PresentMode of the target, e.g. "Composed: Flip".
                    // Text, so not one of the numeric ONLINE_METRIC_NAMES.
                    new OverlayEntryWrapper("OnlinePresentMode")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Present Mode",
                        GroupName = "Present Mode",
                        Value = "N/A",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_2"
                    },

                    // NVIDIA Reflex Frame Warp: whether PresentMon sees warp markers in the target's
                    // frames. Text, and written only with PC latency tracking.
                    new OverlayEntryWrapper("OnlineFrameWarp")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = appConfiguration.UsePcLatency,
                        Description = "Reflex Frame Warp",
                        GroupName = "Frame Warp",
                        Value = "N/A",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = appConfiguration.UsePcLatency,
                        SortKey = "1_2"
                    },

                    // Animation Error
                    new OverlayEntryWrapper("OnlineAnimationError")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Animation Error (ms)",
                        GroupName = "Animation Error",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_3"
                    },

                    // Online metrics
                    // Average
                    new OverlayEntryWrapper("OnlineAverage")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = true,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Real-time average FPS",
                        GroupName = "Average",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_3"
                    },

                    // P1
                    new OverlayEntryWrapper("OnlineP1")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Real-time P1 FPS",
                        GroupName = "P1%",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_4"
                    },

                    // P0.1
                    new OverlayEntryWrapper("OnlineP0dot1")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Real-time P0.1 FPS",
                        GroupName = "P0.1%",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_5"
                    },

                    // P0.2
                    new OverlayEntryWrapper("OnlineP0dot2")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Real-time P0.2 FPS",
                        GroupName = "P0.2%",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_6"
                    },

                    // 1% Low
                    new OverlayEntryWrapper("Online1PercentLow")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = true,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Real-time 1% Low FPS",
                        GroupName = "1% Low",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_7"
                    },

                     // 0.1% Low
                    new OverlayEntryWrapper("Online0dot1PercentLow")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Real-time 0.1% Low FPS",
                        GroupName = "0.1% Low",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_8"
                    },

                    // 0.2% Low
                    new OverlayEntryWrapper("Online0dot2PercentLow")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Real-time 0.2% Low FPS",
                        GroupName = "0.2% Low",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_9"
                    },

                    // GPU Active Time Average
                    new OverlayEntryWrapper("OnlineGpuActiveTimeAverage")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "GPU Active Time Average (ms)",
                        GroupName = "GPUBusy Avg",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_10"
                    },

                    // CPU Active Time Average
                    new OverlayEntryWrapper("OnlineCpuActiveTimeAverage")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "CPU Active Time Average (ms)",
                        GroupName = "CPUBusy Avg",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_11"
                    },

                    // Frame Time Average
                    new OverlayEntryWrapper("OnlineFrameTimeAverage")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Frame Time Average (ms)",
                        GroupName = "Frametime Avg",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_12"
                    },

                    // GPU Active Time Deviation
                    new OverlayEntryWrapper("OnlineGpuActiveTimePercentageDeviation")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "GPU Active Time Deviation (%)",
                        GroupName = "GPUBusy Deviation",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_13"
                    },

                    // Stuttering percentage
                    new OverlayEntryWrapper("OnlineStutteringPercentage")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Stuttering Time (%)",
                        GroupName = "Stuttering",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_14"
                    },

                    // PMD
                    new OverlayEntryWrapper("PmdGpuPowerCurrent")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "PMD GPU Power (W)",
                        GroupName = "PMD GPU Power",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_15"
                    },
                    new OverlayEntryWrapper("PmdCpuPowerCurrent")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "PMD CPU Power (W)",
                        GroupName = "PMD CPU Power",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_16"
                    },
                    new OverlayEntryWrapper("PmdSystemPowerCurrent")
                    {
                        OverlayEntryType = EOverlayEntryType.OnlineMetric,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "PMD System Power (W)",
                        GroupName = "PMD Sys Power",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true,
                        SortKey = "1_17"
                    },
                     new OverlayEntryWrapper("BatteryLifePercent")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Battery Life (%)",
                        GroupName = "Battery Life",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },
                    new OverlayEntryWrapper("BatteryLifeRemaining")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Battery Life Remaining (min)",
                        GroupName = "Battery Life",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },
                    new OverlayEntryWrapper("Ping")
                    {
                        OverlayEntryType = EOverlayEntryType.CX,
                        ShowOnOverlay = false,
                        ShowOnOverlayIsEnabled = true,
                        Description = "Network Ping",
                        GroupName = "Ping",
                        Value = "0",
                        ValueFormat = default,
                        ShowGraph = false,
                        ShowGraphIsEnabled = false,
                        Color = string.Empty,
                        IsEntryEnabled = true
                    },
					//new OverlayEntryWrapper("ThreadAffinityState")
					//{
					//	OverlayEntryType = EOverlayEntryType.CX,
					//	ShowOnOverlay = false,
					//	ShowOnOverlayIsEnabled = true,
					//	Description = "Thread Affinity State",
					//	GroupName = "Thread Affinity",
					//	Value = "Default",
					//	ValueFormat = default,
					//	ShowGraph = false,
					//	ShowGraphIsEnabled = false,
					//	Color = string.Empty
                    //  IsEntryEnabled = true
					//}
            };
        }
    }
}
