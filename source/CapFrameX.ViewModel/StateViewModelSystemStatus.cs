using System;

using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Localization;

namespace CapFrameX.ViewModel
{
    public partial class StateViewModel
    {
        public bool IsResizableBarD3DEnabled => _systemInfo.ResizableBarD3DStatus == ESystemInfoTertiaryStatus.Enabled;

        public bool IsResizableBarD3DStatusValid => _systemInfo.ResizableBarD3DStatus != ESystemInfoTertiaryStatus.Error;

        public bool IsResizableBarVulkanEnabled => _systemInfo.ResizableBarVulkanStatus == ESystemInfoTertiaryStatus.Enabled;

        public bool IsResizableBarVulkanStatusValid => _systemInfo.ResizableBarVulkanStatus != ESystemInfoTertiaryStatus.Error;

        public bool IsResizableBarHardwareEnabled => _systemInfo.ResizableBarHardwareStatus == ESystemInfoTertiaryStatus.Enabled;

        public bool IsResizableBarHardwareStatusValid => _systemInfo.ResizableBarHardwareStatus != ESystemInfoTertiaryStatus.Error;

        public double ResizableBarD3DSize => Math.Round(_systemInfo.PciBarSizeD3D / 1024.0 / 1024);

        public double ResizableBarHardwareSize => Math.Round(_systemInfo.PciBarSizeHardware / 1024.0 / 1024);

        public double ResizableBarVulkanSize => Math.Round(_systemInfo.PciBarSizeVulkan / 1024.0 / 1024);

        public string ResizableBarStatus => GetResizableBarText(_systemInfo.ResizableBarStatus);

        public string ResizableBarStatusColor
        {
            get
            {
                switch (_systemInfo.ResizableBarStatus)
                {
                    case EResizableBarStatus.Enabled:
                        return "LimeGreen";
                    case EResizableBarStatus.Partial:
                    case EResizableBarStatus.Disabled:
                        return "Orange";
                    default:
                        return "Gray";
                }
            }
        }

        public bool IsResizableBarNotApplicable => _systemInfo.ResizableBarStatus == EResizableBarStatus.NotApplicable;

        /// <summary>The status itself is always shown; its tool tip only with something to say.</summary>
        public bool HasResizableBarDetails => IsResizableBarNotApplicable
            || IsResizableBarD3DStatusValid || IsResizableBarVulkanStatusValid || IsResizableBarHardwareStatusValid;

        public bool IsGameModeEnabled => _systemInfo.GameModeStatus == ESystemInfoTertiaryStatus.Enabled;

        public bool IsGameModeStatusValid => _systemInfo.GameModeStatus != ESystemInfoTertiaryStatus.Error;

        public bool IsHAGSEnabled => _systemInfo.HardwareAcceleratedGPUSchedulingStatus == ESystemInfoTertiaryStatus.Enabled;

        public bool IsHAGSStatusValid => _systemInfo.HardwareAcceleratedGPUSchedulingStatus != ESystemInfoTertiaryStatus.Error;

        public bool IsWindowsAnyStatusValid => IsGameModeStatusValid || IsHAGSStatusValid;

		public void UpdateSystemInfoStatus()
        {
            RaisePropertyChanged(nameof(IsResizableBarD3DEnabled));
            RaisePropertyChanged(nameof(IsResizableBarD3DStatusValid));
            RaisePropertyChanged(nameof(IsResizableBarVulkanEnabled));
            RaisePropertyChanged(nameof(IsResizableBarVulkanStatusValid));
            RaisePropertyChanged(nameof(IsResizableBarHardwareEnabled));
            RaisePropertyChanged(nameof(IsResizableBarHardwareStatusValid));
            RaisePropertyChanged(nameof(ResizableBarD3DSize));
            RaisePropertyChanged(nameof(ResizableBarHardwareSize));
            RaisePropertyChanged(nameof(ResizableBarVulkanSize));
            RaisePropertyChanged(nameof(IsResizableBarNotApplicable));
            RaisePropertyChanged(nameof(ResizableBarStatus));
            RaisePropertyChanged(nameof(ResizableBarStatusColor));
            RaisePropertyChanged(nameof(HasResizableBarDetails));
            RaisePropertyChanged(nameof(IsGameModeEnabled));
            RaisePropertyChanged(nameof(IsGameModeStatusValid));
            RaisePropertyChanged(nameof(IsHAGSEnabled));
            RaisePropertyChanged(nameof(IsHAGSStatusValid));
            RaisePropertyChanged(nameof(IsWindowsAnyStatusValid));
		}

        /// <summary>The words of the status bar and the Info page.</summary>
        internal static string GetResizableBarText(EResizableBarStatus status)
        {
            switch (status)
            {
                case EResizableBarStatus.Enabled:
                    return CxLang.T("StateViewModelSystemStatus_On");
                case EResizableBarStatus.Partial:
                    return CxLang.T("StateViewModelSystemStatus_Partial");
                case EResizableBarStatus.Disabled:
                    return CxLang.T("StateViewModelSystemStatus_Off");
                case EResizableBarStatus.NotApplicable:
                    return CxLang.T("StateViewModelSystemStatus_NotApplicable");
                default:
                    return CxLang.T("InfoViewModel_Unknown");
            }
        }
    }
}
