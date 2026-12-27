using CapFrameX.Capture.Contracts;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Contracts.Update;
using CapFrameX.Data;
using CapFrameX.EventAggregation.Messages;
using Microsoft.Extensions.Logging;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;
using System;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;

namespace CapFrameX.ViewModel
{
	public partial class StateViewModel : BindableBase
	{
		private const int SystemInfoStatusTimeoutMilliseconds = 5000;

		private readonly IEventAggregator _eventAggregator;
		private readonly IAppConfiguration _appConfiguration;
		private readonly ICaptureService _captureService;
		private readonly IOverlayService _overlayService;
		private readonly IAppVersionProvider _appVersionProvider;
		private readonly IRTSSService _rTSSService;
		private readonly ISystemInfo _systemInfo;
		private static ILogger<StateViewModel> _logger;

		private bool _isCaptureModeActive;
		private bool _isOverlayActive;
		private HookOverlayStatus _hookOverlayStatus;
		private bool _isHookOverlayStatusVisible;
		private Task _systemInfoStatusUpdateTask;
		private bool _isSystemInfoRefreshPending;

		private bool IsBeta => _appVersionProvider.GetReleaseChannel() == EUpdateChannel.Beta;

		/// <summary>
		/// Backs the overlay toggle of the status bar. Setting it switches the overlay like the
		/// hotkey does; the shown state follows the overlay stream, so a refused activation
		/// springs back and any other switch (hotkey, Overlay tab, capture) shows up here.
		/// </summary>
		public bool IsOverlayActive
		{
			get { return _isOverlayActive; }
			set
			{
				if (value != _isOverlayActive)
					OverlayActivation.TrySet(_appConfiguration, _overlayService,
						_rTSSService.IsRTSSInstalled(), value);
				RaisePropertyChanged();
			}
		}

		/// <summary>
		/// False while the overlay renderer is set to Off; the status bar toggle is disabled then.
		/// </summary>
		public bool CanSwitchOverlay => _appConfiguration.OverlayRenderer != EOverlayRenderer.Off;

		public string OverlayToggleToolTip
		{
			get
			{
				if (!CanSwitchOverlay)
					return CxLang.T("OverlayView_OverlayRendererIsOff");

				string hotkey = _appConfiguration.OverlayHotKey;
				return string.IsNullOrWhiteSpace(hotkey)
					? CxLang.T("StateViewModel_SwitchTheOverlayOnOrOff")
					: CxLang.Format("StateViewModel_SwitchTheOverlayOnOrOffHotkey0", hotkey);
			}
		}

		public bool IsHookOverlayStatusVisible
		{
			get { return _isHookOverlayStatusVisible; }
			private set
			{
				_isHookOverlayStatusVisible = value;
				RaisePropertyChanged();
			}
		}

		public string HookOverlayStatusText
			=> CxLang.TranslateEnum(_hookOverlayStatus?.State ?? EHookOverlayStatus.Waiting);

		public string HookOverlayStatusColor
		{
			get
			{
				if (_hookOverlayStatus == null) return "Orange";
				switch (_hookOverlayStatus.State)
				{
					case EHookOverlayStatus.Active: return "LimeGreen";
					case EHookOverlayStatus.Unavailable: return "DarkOrange";
					// Deliberate and final for this process (restart the game, or the hook-free
					// overlay standing in for an anti-cheat title or Direct3D 9), so it must not
					// read as a transient "Waiting" orange, but it is not a malfunction either.
					case EHookOverlayStatus.Blocked: return "Goldenrod";
					// Same as Blocked: the next launch applies the next stage, nothing is broken.
					case EHookOverlayStatus.RestartPending: return "Goldenrod";
					case EHookOverlayStatus.Probing: return "Orange";
					case EHookOverlayStatus.Error: return "OrangeRed";
					case EHookOverlayStatus.Disabled:
					case EHookOverlayStatus.Hidden: return "Gray";
					default: return "Orange";
				}
			}
		}

		public string HookOverlayStatusToolTip => _hookOverlayStatus?.Detail ??
			CxLang.T("StateViewModel_WaitingForHookStatus");

		public bool IsCaptureModeActive
		{
			get { return _isCaptureModeActive; }
			set
			{
				_isCaptureModeActive = value;
				RaisePropertyChanged();
			}
		}
		public bool IsLoggingActive
		{
			get { return _appConfiguration.UseSensorLogging; }
			set
			{
				_appConfiguration.UseSensorLogging = value;
				RaisePropertyChanged();
			}
		}

		/// <summary>
		/// Backs the update indicator on the right of the status bar. The shared instance also
		/// backs the update tab in the options popup and the embedded dialog.
		/// </summary>
		public UpdateViewModel UpdateViewModel { get; }

		public string VersionString
		{
			get
			{
				var version = _appVersionProvider.GetAppVersion();
				var versionString = $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}.{Math.Max(version.Revision, 0)}";

				return IsBeta ? $"{versionString} Beta" : versionString;
			}
		}

		public bool IsLoggedIn { get; private set; }

		public string InfoToolTipText => GetInfoText();

		public ICommand UpdateStatusInfoCommand { get; }

		public StateViewModel(IEventAggregator eventAggregator,
			IAppConfiguration appConfiguration,
			ICaptureService captureService,
			IOverlayService overlayService,
			IHookOverlayStatusService hookOverlayStatusService,
			UpdateViewModel updateViewModel,
			IAppVersionProvider appVersionProvider,
			LoginManager loginManager,
			IRTSSService rTSSService,
			ISystemInfo systemInfo,
			ISensorService sensorService,
			ILogger<StateViewModel> logger)
		{
			_eventAggregator = eventAggregator;
			_appConfiguration = appConfiguration;
			_captureService = captureService;
			_overlayService = overlayService;
			UpdateViewModel = updateViewModel;
			_appVersionProvider = appVersionProvider;
			_rTSSService = rTSSService;
			_systemInfo = systemInfo;
			_logger = logger;

			UpdateStatusInfoCommand = new DelegateCommand(RefreshSystemInfo);
			CxLang.Instance.PropertyChanged += (_, __) =>
			{
				RaisePropertyChanged(nameof(IsCaptureModeActive));
				RaisePropertyChanged(nameof(IsOverlayActive));
				RaisePropertyChanged(nameof(IsLoggingActive));
				RaisePropertyChanged(nameof(IsLoggedIn));
				RaisePropertyChanged(nameof(IsGameModeEnabled));
				RaisePropertyChanged(nameof(IsHAGSEnabled));
				RaisePropertyChanged(nameof(HookOverlayStatusText));
				RaisePropertyChanged(nameof(ResizableBarStatus));
				RaisePropertyChanged(nameof(OverlayToggleToolTip));
			};

			IsCaptureModeActive = false;
			ShowOverlayActive(_appConfiguration.IsOverlayActive &&
				_appConfiguration.CanShowOverlay(rTSSService.IsRTSSInstalled()));
			IsHookOverlayStatusVisible = _appConfiguration.EnableHookOverlay;
			ApplyHookOverlayStatus(hookOverlayStatusService.Current);
			Dispatcher uiDispatcher = Dispatcher.CurrentDispatcher;

			hookOverlayStatusService.StatusStream.Subscribe(status =>
			{
				Action apply = () => ApplyHookOverlayStatus(status);
				if (uiDispatcher.CheckAccess()) apply();
				else uiDispatcher.BeginInvoke(apply);
			});

			_appConfiguration.OnValueChanged
				.Where(x => x.key == nameof(IAppConfiguration.EnableHookOverlay))
				.Subscribe(x =>
				{
					Action apply = () => IsHookOverlayStatusVisible = (bool)x.value;
					if (uiDispatcher.CheckAccess()) apply();
					else uiDispatcher.BeginInvoke(apply);
				});

			_appConfiguration.OnValueChanged
				.Where(x => x.key == nameof(IAppConfiguration.OverlayHotKey))
				.Subscribe(_ => RaisePropertyChanged(nameof(OverlayToggleToolTip)));

			_appConfiguration.OnValueChanged
				.Where(x => x.key == nameof(IAppConfiguration.OverlayRenderer))
				.Subscribe(_ =>
				{
					Action apply = () =>
					{
						RaisePropertyChanged(nameof(CanSwitchOverlay));
						RaisePropertyChanged(nameof(OverlayToggleToolTip));
					};
					if (uiDispatcher.CheckAccess()) apply();
					else uiDispatcher.BeginInvoke(apply);
				});

			// Resizable BAR is the one of the selected adapter, which the sensor service knows once
			// it has opened the hardware.
			_appConfiguration.OnValueChanged
				.Where(x => x.key == nameof(IAppConfiguration.GraphicsAdapter))
				.Subscribe(_ => uiDispatcher.BeginInvoke(new Action(RefreshSystemInfo)));
			sensorService.SensorServiceCompletionSource.Task.ContinueWith(
				_ => uiDispatcher.BeginInvoke(new Action(RefreshSystemInfo)), TaskScheduler.Default);

			_captureService.IsCaptureModeActiveStream
				.Subscribe(state => IsCaptureModeActive = state);

			sensorService.IsLoggingActiveStream
				.Subscribe(state => IsLoggingActive = state);

			_overlayService.IsOverlayActiveStream
				.Subscribe(ShowOverlayActive);

			IsLoggedIn = loginManager.State.Token != null;

			_eventAggregator.GetEvent<PubSubEvent<AppMessages.LoginState>>().Subscribe(state =>
			{
				IsLoggedIn = state.IsLoggedIn;
				RaisePropertyChanged(nameof(IsLoggedIn));
			});

			_eventAggregator.GetEvent<PubSubEvent<ViewMessages.UpdateSystemInfo>>().Subscribe(msg =>
			{
				UpdateSystemInfoStatus();
			});

			Dispatcher.CurrentDispatcher.BeginInvoke(
				new Action(RefreshSystemInfo),
				DispatcherPriority.ApplicationIdle);
		}

		private void ShowOverlayActive(bool active)
		{
			_isOverlayActive = active;
			RaisePropertyChanged(nameof(IsOverlayActive));
		}

		private void ApplyHookOverlayStatus(HookOverlayStatus status)
		{
			_hookOverlayStatus = status;
			RaisePropertyChanged(nameof(HookOverlayStatusText));
			RaisePropertyChanged(nameof(HookOverlayStatusColor));
			RaisePropertyChanged(nameof(HookOverlayStatusToolTip));
		}

		public async void RefreshSystemInfo()
		{
			await RefreshSystemInfoAsync();
		}

		private async Task RefreshSystemInfoAsync()
		{
			// The running update may have asked for the adapter before it changed.
			if (_systemInfoStatusUpdateTask != null && !_systemInfoStatusUpdateTask.IsCompleted)
			{
				_isSystemInfoRefreshPending = true;
				return;
			}

			var refreshTask = Task.Run(() => _systemInfo.SetSystemInfosStatus());
			_systemInfoStatusUpdateTask = refreshTask;

			try
			{
				var timeoutTask = Task.Delay(SystemInfoStatusTimeoutMilliseconds);
				var completedTask = await Task.WhenAny(refreshTask, timeoutTask);

				if (completedTask != refreshTask)
				{
					_logger.LogWarning("System info status update timed out after {timeoutMilliseconds} ms.", SystemInfoStatusTimeoutMilliseconds);
					_ = refreshTask.ContinueWith(task =>
					{
						_logger.LogError(task.Exception.Flatten(), "Error while updating system info status after timeout.");
					}, TaskContinuationOptions.OnlyOnFaulted);
					return;
				}

				await refreshTask;
				UpdateSystemInfoStatus();
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Error while updating system info status.");
			}
			finally
			{
				if (ReferenceEquals(_systemInfoStatusUpdateTask, refreshTask) && refreshTask.IsCompleted)
				{
					_systemInfoStatusUpdateTask = null;
					if (_isSystemInfoRefreshPending)
					{
						_isSystemInfoRefreshPending = false;
						RefreshSystemInfo();
					}
				}
			}
		}

		private string GetInfoText()
		{
			string info;
			try
			{
				var version = _appVersionProvider.GetAppVersion();
				info = CxLang.Format("StateViewModel_Revision0", version.Revision);
			}
			catch
			{
				info = CxLang.T("StateViewModel_NoInfoAvailable");
			}

			return info;
		}
	}
}
