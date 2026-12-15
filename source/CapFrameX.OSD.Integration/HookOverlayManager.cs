using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.PresentMonInterface;
using Serilog;
using Serilog.Events;

namespace CapFrameX.OSD.Integration
{
    /// <summary>
    /// Drives the in-game hook overlay from CapFrameX's OWN process detection: it watches
    /// the detected game PID (the same <c>IProcessService.ProcessIdStream</c> the overlay/
    /// capture pipeline uses) and, when the hook overlay is enabled, injects
    /// cfx_osd_hook.dll straight into that process — no manual injector, no proxy DLL.
    ///
    /// Opt-in via <see cref="IAppConfiguration.EnableHookOverlay"/>. Each PID is successfully
    /// injected at most once; failures use a per-PID exponential retry backoff. A PID that has
    /// exited is forgotten so a relaunch re-injects. Injection runs off the caller thread and
    /// never throws into the app.
    /// </summary>
    public sealed partial class HookOverlayManager : IDisposable
    {
        private const string HookDllName = "cfx_osd_hook.dll";
        internal const ulong HookHandshakeTimeoutMs = 3000;
        // A status mapping with HooksArmed but no PresentSeen means injection completed, yet the
        // title's actual presenter is bypassing the patched DXGI vtable (for example an XeSS-FG
        // proxy swapchain). Do not leave the OSD on Waiting forever in that state.
        internal const ulong HookFirstPresentTimeoutMs = 15000;
        // The injected hook reports Present activity long before it can draw. If it never gets
        // past that stage the overlay would silently stay invisible forever, so bound it and
        // report the in-game overlay as unavailable instead.
        internal const ulong HookRendererReadyTimeoutMs = 10000;
        // A game that switches its frame-generation setup at runtime rewrites which runtime owns
        // presentation, and that can invalidate a stage the probe already verified minutes ago.
        // While the overlay is standing down, re-scan the target's modules and re-plan when the
        // evidence signature really changed. All three bounds exist so a title whose runtimes
        // come and go cannot keep the ladder restarting: the overlay has to be down for a while,
        // scans stay rare, and a process gets only so many re-plans.
        internal const ulong ProbeRearmStandDownMs = 3000;
        internal const ulong ProbeEvidenceRescanIntervalMs = 2000;
        internal const ulong MaxEvidenceRescanIntervalMs = 30000;
        internal const int MaxProbeRearmsPerProcess = 4;
        internal const int EarlyInjectionPollMs = 25;
        internal const string ProcessStartTraceQuery =
            "SELECT * FROM Win32_ProcessStartTrace";
        // How long the 25 ms probe keeps running once no target process is present any more.
        // The probe exists to catch a process BEFORE it creates its swapchain, so the fast rate
        // is only worth paying for while such a process actually exists or is about to. A
        // process-start subscription re-arms it; this bounds the tail after it goes quiet.
        internal const int EarlyInjectionIdleTicksBeforeStandDown = 40; // ~1 s
        // Evidence used only to prove which frame-generation presenter caused a late attachment.
        // It is deliberately separate from the module used on the next launch: waiting for a
        // dynamically loaded XeSS-FG DLL is already too late when the title initializes it before
        // the 25-ms process scan can inject the hook.
        private static readonly string[] EarlyInjectionEvidenceModules =
        {
            "sl.interposer.dll",
            "libxess_fg.dll",
        };
        // Some DXGI games create a Vulkan instance for auxiliary APIs such as upscalers, which
        // maps the implicit layer although Vulkan never owns a presenting swapchain. Keep the
        // real-Vulkan startup race closed for a bounded interval, then trust sustained DXGI
        // presentation if the layer has never published a Vulkan present.
        internal const ulong VulkanLayerFirstPresentGraceMs = 5000;
        private static readonly long VulkanProbeRetryTicks =
            Math.Max(1, Stopwatch.Frequency / 10L);
        private static readonly long VulkanLayerFirstPresentGraceTicks = Math.Max(1,
            Stopwatch.Frequency * (long)VulkanLayerFirstPresentGraceMs / 1000L);

        private readonly IAppConfiguration _appConfiguration;
        private readonly IDisposable _pidSub;
        private readonly IDisposable _enabledSub;
        private readonly IDisposable _visibilitySub;
        // The show's subscription behind the publishers' (ShowAfterPublishers); null until then.
        private IDisposable _showSub;
        private volatile bool _showFollowsPublishers;
        private readonly IDisposable _runtimeSub;
        private readonly BehaviorSubject<bool> _hookFreeFallbackStream =
            new BehaviorSubject<bool>(false);
        private readonly HookVisibilityChannel _visibility;
        private readonly HookOverlayStatusService _statusService;
        private readonly Timer _statusTimer;
        private readonly Timer _earlyInjectionTimer;
        private readonly string _dllPath;         // x64 hook DLL
        private readonly string _dllPathX86;      // x86 hook DLL (32-bit targets)
        private readonly object _gate = new object();
        private readonly object _stateGate = new object();
        private readonly object _availabilityGate = new object();
        private readonly int _processIdColumnIndex;
        private readonly int _runtimeColumnIndex;
        private readonly HashSet<int> _injected = new HashSet<int>();
        private readonly HashSet<int> _successfulInjections = new HashSet<int>();
        private readonly InjectionRetryBackoff _injectionRetryBackoff =
            new InjectionRetryBackoff();
        private readonly InjectionCompatibilityDelay _compatibilityDelay =
            new InjectionCompatibilityDelay();
        private readonly Dictionary<int, HookCompatibilityChannel> _compatibilityChannels =
            new Dictionary<int, HookCompatibilityChannel>();
        private readonly Dictionary<int, string> _policyBlocks = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _vulkanBlocks = new Dictionary<int, string>();
        private readonly Dictionary<int, long> _nextVulkanProbe = new Dictionary<int, long>();
        private readonly Dictionary<int, long> _vulkanLayerAwaitingFirstPresentSince =
            new Dictionary<int, long>();
        // Evaluated ONCE per process: neither the foreign overlay modules nor the process start
        // time can change while the process lives, so a re-scan could only produce log noise.
        private readonly Dictionary<int, string> _foreignOverlayBlocks = new Dictionary<int, string>();
        // Learned only after a hook was armed for 15 seconds without seeing Present. Such a
        // title has already passed the target policy and proven that late attachment is too late
        // (typically a private frame-generation presenter). While CapFrameX remains running we
        // watch for the same executable to relaunch. Injection is never triggered by process
        // visibility alone: a known presenter module must first be mapped, keeping our DLL out of
        // the executable's fragile CRT/loader startup phase.
        private readonly Dictionary<string, EarlyInjectionTarget> _earlyInjectionTargets =
            new Dictionary<string, EarlyInjectionTarget>(StringComparer.OrdinalIgnoreCase);
        private int _earlyInjectionProbeActive;
        // The process-start callback and the timer callback run on different threads.
        private int _earlyInjectionIdleTicks;
        private ManagementEventWatcher _processStartWatcher;
        private volatile bool _enabled;
        private volatile bool _targetAllowed;
        private volatile int _currentPid;
        private volatile string _currentProcessName;
        private volatile string _currentRuntime;
        // Decides _currentRuntime from the target's rows; guarded by _stateGate.
        private readonly PresentRuntimeTracker _runtimeTracker = new PresentRuntimeTracker();
        private volatile bool _disposed;
        private bool _injectionInProgress;
        private bool _injectionSucceeded;
        private bool _inGameUnavailable;
        private bool _hookFreeFallbackActive;
        private ulong _injectionSucceededTickMs;
        private ulong _lastNativeStatusTickMs;
        // Tick of the latest PresentMon frame row of the selected PID; zero until it delivered one.
        // Guarded by _stateGate, like the PID it belongs to.
        private ulong _lastTargetFrameRowTickMs;
        private bool _foreignPresenterActive;
        private bool _earlyInjectionRequired;
        // The compatibility stage ladder under observation for the selected PID. Planned when
        // an injection is attempted, replaced on every PID change; it owns the stage clocks
        // that used to be latched per PID in this class.
        private HookCompatibilityProbeSession _probeSession;
        // The evidence signature that session was planned from, how long the overlay has been
        // standing down since it settled, and how often this PID was already re-planned.
        private string _probeEvidenceSignature;
        private ulong _probeStandDownSinceTickMs;
        private ulong _nextEvidenceRescanTickMs;
        private ulong _evidenceRescanIntervalMs;
        private int _probeRearmCount;
        // The sessions of injected processes that are not the selected PID (guarded by _stateGate).
        private readonly HookProbeSessionShelf _parkedProbeSessions = new HookProbeSessionShelf();
        private readonly IHookLearnedProfileStore _learnedStore;
        private readonly IReadOnlyDictionary<string, HookCompatibilityProfile> _compatibilityProfiles;
        private readonly HookProfileReportService _profileReports;
        private readonly IDisposable _learnedStoreSub;
        private readonly Lazy<string> _hookBuildHash;
        // Learning is mandatory; legacy HookOverlayAutoCompatibility=false settings are ignored.
        private const bool _autoCompatibility = true;
        private volatile int _statusPollIntervalMs = HookCompatibilityProbeSession.IdlePollIntervalMs;
        private volatile int _requestedPollIntervalMs = HookCompatibilityProbeSession.IdlePollIntervalMs;
        private readonly object _identityGate = new object();
        private int _identityPid;
        private string _identityName;
        private string _identityPath;
        private int _injectionStatusPid;
        private string _lastInjectionError;
        private string _nativeFallbackReason;
        private string _inGameUnavailableReason;
        private string _targetBlockReason;
        private string _vulkanBlockReason;
        private string _foreignOverlayBlockReason;
        // When the USER switched the in-game hook on at runtime. A process that already existed at
        // that moment gets injected MID-SESSION, into a live device other overlays draw into.
        // MinValue while the hook was merely enabled by the stored configuration at startup:
        // CapFrameX starting next to an already running game is the normal case, not a renderer
        // switch, and must never be blocked — otherwise restarting CapFrameX disables the overlay
        // for every game that happens to be open.
        private DateTime _hookEnabledAtUtc = DateTime.MinValue;
        private ulong _injectionDelayUntilTickMs;
        private string _injectionDelayProfile;

        /// <param name="processIdStream">The detected-game PID stream (IProcessService.ProcessIdStream).</param>
        /// <param name="dllPathOverride">Optional explicit path to cfx_osd_hook.dll.</param>
        /// <param name="learnedStore">Learned compatibility profiles; null keeps them in memory.</param>
        /// <param name="configurationFolder">Optional per-user or portable configuration folder for profile overrides.</param>
        public HookOverlayManager(IAppConfiguration appConfiguration, IObservable<int> processIdStream,
            IObservable<string[]> frameDataStream, int processIdColumnIndex, int runtimeColumnIndex,
            string dllPathOverride = null, HookOverlayStatusService statusService = null,
            HookLearnedProfileStore learnedStore = null, HookProfileReportService profileReports = null,
            string configurationFolder = null)
            : this(appConfiguration, processIdStream, frameDataStream, processIdColumnIndex,
                runtimeColumnIndex, HookVisibilityChannel.EventName, dllPathOverride, statusService,
                learnedStore, profileReports, configurationFolder)
        {
        }

        // Tests use a visibility event of their own instead of the live one. The event is
        // system-wide: until 2026-12-12 every manager a test built reset the event of a running
        // CapFrameX, so a test run hid the overlay in the game beside it until the next change of
        // its visibility (The Last Caretaker: hidden at the second the tests started).
        internal HookOverlayManager(IAppConfiguration appConfiguration, IObservable<int> processIdStream,
            IObservable<string[]> frameDataStream, int processIdColumnIndex, int runtimeColumnIndex,
            string visibilityEventName, string dllPathOverride = null,
            HookOverlayStatusService statusService = null, HookLearnedProfileStore learnedStore = null,
            HookProfileReportService profileReports = null, string configurationFolder = null)
        {
            _appConfiguration = appConfiguration ?? throw new ArgumentNullException(nameof(appConfiguration));
            if (processIdStream == null) throw new ArgumentNullException(nameof(processIdStream));
            if (frameDataStream == null) throw new ArgumentNullException(nameof(frameDataStream));
            if (processIdColumnIndex < 0) throw new ArgumentOutOfRangeException(nameof(processIdColumnIndex));
            if (runtimeColumnIndex < 0) throw new ArgumentOutOfRangeException(nameof(runtimeColumnIndex));

            _processIdColumnIndex = processIdColumnIndex;
            _runtimeColumnIndex = runtimeColumnIndex;

            // Load once before any subscription can synchronously plan or inject a target.
            _compatibilityProfiles = HookCompatibilityProfileCatalog.LoadProfiles(
                Path.Combine(AppContext.BaseDirectory, HookCompatibilityProfileCatalog.FileName),
                string.IsNullOrWhiteSpace(configurationFolder) ? null :
                    Path.Combine(configurationFolder, HookCompatibilityProfileCatalog.FileName));

            _dllPath = dllPathOverride ?? ResolveHookAsset(HookDllName, "CFX_HOOK_DLL");
            _dllPathX86 = ResolveHookAsset(Path.Combine("x86", HookDllName), "CFX_HOOK_DLL_X86");
            _enabled = appConfiguration.EnableHookOverlay;
            _statusService = statusService ?? new HookOverlayStatusService();
            _learnedStore = learnedStore ?? new HookLearnedProfileStore(null);
            _profileReports = profileReports;
            // A learned entry is only trusted for the hook build that produced it.
            _hookBuildHash = new Lazy<string>(() => ComputeHookTag(_dllPath));
            _learnedStoreSub = _learnedStore.Changes
                .Subscribe(_ => AddConfiguredEarlyInjectionTargets());

            // Mirror the hook overlay's effective visibility to the in-game hook via a named event;
            // the hook reads it each present and skips drawing while it is reset. The hook must draw
            // only while it is BOTH enabled ("In-game hook overlay") AND toggled on (ALT+O =
            // IsOverlayActive), so unchecking the box hides the resident overlay LIVE — otherwise the
            // already-injected hook keeps drawing (it doesn't otherwise learn it was disabled).
            _visibility = HookVisibilityChannel.Create(
                _enabled && appConfiguration.IsOverlayActive && IsDxgiRuntime(_currentRuntime),
                visibilityEventName);

            // BehaviorSubject-backed streams can emit synchronously from Subscribe. Create the
            // early-start timer first because that initial PID 0 passes through OnProcessId and
            // may arm the watcher before the constructor reaches the subscription assignment.
            _earlyInjectionTimer = new Timer(_ => ProbeEarlyInjectionTargets(), null,
                Timeout.Infinite, Timeout.Infinite);

            _enabledSub = appConfiguration.OnValueChanged
                .Where(x => x.key == nameof(IAppConfiguration.EnableHookOverlay))
                .Subscribe(x => OnEnabledChanged((bool)x.value));

            // The hide hides the hook here, before the publishers withdraw its data. The show moves
            // behind them once ShowAfterPublishers was called (see there).
            _visibilitySub = appConfiguration.OnValueChanged
                .Where(x => x.key == nameof(IAppConfiguration.IsOverlayActive))
                .Subscribe(x =>
                {
                    if (!_showFollowsPublishers || !(x.value is bool shown && shown))
                        UpdateHookVisibility();
                });

            // Only act on a genuinely new PID; ignore repeats and the 0 placeholder.
            _pidSub = processIdStream
                .DistinctUntilChanged()
                .Subscribe(OnProcessId);

            // The row paths only read the target policy's verdict; its evaluations run in the
            // background and report a new verdict here.
            HookTargetPolicy.VerdictChanged += OnTargetVerdictChanged;
            _runtimeSub = frameDataStream.Subscribe(OnFrameRow);
            _statusTimer = new Timer(_ => PublishStatus(), null, 1000, 1000);
            AddConfiguredEarlyInjectionTargets();
            // Arm the subscription before the first probe tick so a target that starts during
            // startup cannot slip through the gap between the two.
            StartProcessStartWatcher();
            PublishStatus();
        }

        /// <summary>
        /// True while the in-game renderer is selected but can never draw in the target: the
        /// target policy refuses the hook for good (an anti-cheat module, Ricochet, the injection
        /// blacklist, <see cref="HookTargetPolicy.RequestsHookFreeFallback"/>), or the target
        /// presents through Direct3D 9 (<see cref="RuntimeRequestsHookFreeFallback"/>).
        /// Transient: the stored renderer selection stays in-game.
        /// </summary>
        public IObservable<bool> HookFreeFallbackStream =>
            _hookFreeFallbackStream.DistinctUntilChanged();

        private void OnEnabledChanged(bool enabled)
        {
            if (!enabled) ResetVulkanLearning();
            if (enabled && !_enabled)
            {
                _hookEnabledAtUtc = DateTime.UtcNow;
                // A process blocked under the previous activation must be re-evaluated against
                // the new timestamp instead of inheriting a verdict from a past session.
                lock (_gate) _foreignOverlayBlocks.Clear();
                lock (_stateGate) _foreignOverlayBlockReason = null;
            }
            _enabled = enabled;
            if (enabled)
            {
                StartProcessStartWatcher();
                ArmEarlyInjectionProbe();
            }
            else
            {
                StopEarlyInjectionProbe();
                StopProcessStartWatcher();
            }
            UpdateHookVisibility(); // disabling hides the resident hook immediately (no game restart)
            UpdateInGameAvailability();
            if (_enabled && IsDxgiRuntime(_currentRuntime))
            {
                int pid = _currentPid;
                if (pid > 0) TryInjectAsync(pid);
            }
            PublishStatus();
        }

        /// <summary>
        /// Makes the show raise the hook's visibility only after the observers that subscribed to
        /// <see cref="IAppConfiguration.OnValueChanged"/> before this call: the metrics and design
        /// publishers, which publish their snapshots for the shown overlay there. A hide still hides
        /// the hook first, before they withdraw its data. Call once, after constructing them.
        /// Raised first, the visibility let the hook read the hide state for a present or two: on
        /// 2026-12-12 it dropped the design for the classic layout for about 20 ms after one of three
        /// captures and parsed it again ("custom design cleared -> classic entries").
        /// </summary>
        public void ShowAfterPublishers()
        {
            if (_showSub != null) return;
            _showFollowsPublishers = true;
            _showSub = _appConfiguration.OnValueChanged
                .Where(x => x.key == nameof(IAppConfiguration.IsOverlayActive) &&
                            x.value is bool shown && shown)
                .Subscribe(_ => UpdateHookVisibility());
        }

        // Tests observe every visibility update (the event itself is Global\ and needs rights).
        internal Action<bool> VisibilityUpdated { get; set; }

        // The hook draws only while it is BOTH enabled and toggled on (ALT+O). Push that combined
        // state to the in-game hook through the named visibility event. A hook that stood down
        // stays hidden; nothing else takes its place.
        private void UpdateHookVisibility()
        {
            bool targetAllowed;
            bool unavailable;
            lock (_stateGate)
            {
                targetAllowed = _targetAllowed;
                unavailable = _inGameUnavailable;
            }

            bool visible = _enabled && _appConfiguration.IsOverlayActive &&
                targetAllowed && !unavailable && IsDxgiRuntime(_currentRuntime);
            _visibility.SetVisible(visible);
            VisibilityUpdated?.Invoke(visible);
        }

        private void OnProcessId(int pid)
        {
            int previousPid;
            string processName = ResolveProcessName(pid);
            HookCompatibilityProbeSession resumed = null;
            IReadOnlyList<HookProbeAction> resumeActions = null;
            lock (_stateGate)
            {
                previousPid = _currentPid;
                _currentPid = pid;
                _currentProcessName = processName;
                _currentRuntime = null;
                _runtimeTracker.Reset();
                _targetAllowed = false;
                _injectionStatusPid = pid;
                _injectionInProgress = false;
                _injectionSucceeded = false;
                _injectionSucceededTickMs = 0;
                _lastNativeStatusTickMs = 0;
                _lastTargetFrameRowTickMs = 0;
                _foreignPresenterActive = false;
                _earlyInjectionRequired = false;
                // The session of another process is parked, not dropped: its hook stays injected
                // and gets no second plan, so switching the target away and back keeps its stage,
                // verdicts and pending restart. A session planned before its process was selected
                // (every early injection, see ResolveStage) waits on the shelf as well.
                int rearmCount = 0;
                if (_probeSession != null && _probeSession.ProcessId != pid)
                {
                    _parkedProbeSessions.Park(_probeSession, _probeRearmCount);
                    _probeSession = null;
                }
                _parkedProbeSessions.Prune(IsProcessAlive);
                if (_probeSession == null && pid > 0 &&
                    _parkedProbeSessions.TryTake(pid, out HookCompatibilityProbeSession parked,
                        out rearmCount))
                {
                    _probeSession = resumed = parked;
                    resumeActions = parked.ResumeAfterParking(HookStatusProbe.CurrentTickCount);
                }
                _probeEvidenceSignature = _probeSession?.Evidence?.Signature;
                _probeStandDownSinceTickMs = 0;
                _nextEvidenceRescanTickMs = 0;
                _evidenceRescanIntervalMs = 0;
                _probeRearmCount = rearmCount;
                _lastInjectionError = null;
                _nativeFallbackReason = _probeSession?.FallbackReason;
                _inGameUnavailableReason = null;
                _targetBlockReason = null;
                _vulkanBlockReason = null;
                _foreignOverlayBlockReason = null;
                _injectionDelayUntilTickMs = 0;
                _injectionDelayProfile = null;
            }
            if (previousPid > 0 && previousPid != pid)
            {
                ForgetTargetIdentity();
                // Selection changing does not prove a game crash or a clean exit.
                _profileReports?.End(previousPid, "target-changed");
                ResetVulkanLearning();
                HookTargetPolicy.Invalidate(previousPid);
                lock (_gate)
                {
                    _injectionRetryBackoff.Reset(previousPid);
                    _compatibilityDelay.Reset(previousPid);
                    _vulkanBlocks.Remove(previousPid);
                    _nextVulkanProbe.Remove(previousPid);
                    _vulkanLayerAwaitingFirstPresentSince.Remove(previousPid);
                    _foreignOverlayBlocks.Remove(previousPid);
                    VulkanLayerModuleProbe.Invalidate(previousPid);
                    DisposeCompatibilityChannelLocked(previousPid);
                }
            }
            // Forget stale PIDs so a relaunch re-injects, and so a reused PID cannot inherit the
            // "already injected" mark of the process that previously held it. Pruning by liveness
            // clears exactly that, and leaves a still running, merely re-selected process alone.
            PruneExited();
            lock (_gate)
            {
                // A newly selected process must never inherit retry or probe state from a
                // previously selected process whose PID has since been reused.
                _injectionRetryBackoff.Reset(pid);
                _compatibilityDelay.Reset(pid);
                _vulkanBlocks.Remove(pid);
                _nextVulkanProbe.Remove(pid);
                _vulkanLayerAwaitingFirstPresentSince.Remove(pid);
                VulkanLayerModuleProbe.Invalidate(pid);
                DisposeCompatibilityChannelLocked(pid);
            }
            bool injectionAlreadySucceeded;
            lock (_gate)
                injectionAlreadySucceeded = _successfulInjections.Contains(pid);
            if (injectionAlreadySucceeded)
            {
                // An early injection normally finishes before PresentMon selects the process.
                // Rehydrate the selected-PID state so handshake timeout and status reporting do
                // not treat the already resident hook as an injection that never started.
                SetInjectionStatus(pid, inProgress: false, succeeded: true, error: null);
            }
            if (resumed != null)
            {
                // A session that never saw a status sample was planned before its process was
                // selected (an early injection, see ResolveStage) and only starts now.
                if (resumed.HasStatusSample)
                    Log.Information(
                        "HookOverlay: resumed the compatibility probe of pid {pid} ('{process}') at stage {index}/{count} ({stage}) after another process was the overlay target",
                        pid, processName ?? "unknown", resumed.StageNumber, resumed.StageCount,
                        resumed.CurrentStage?.DisplayName ?? "none");
                else
                    Log.Information(
                        "HookOverlay: the compatibility probe of pid {pid} ('{process}') at stage {index}/{count} ({stage}) starts now that the process is the overlay target; it was injected before",
                        pid, processName ?? "unknown", resumed.StageNumber, resumed.StageCount,
                        resumed.CurrentStage?.DisplayName ?? "none");
                ExecuteProbeActions(pid, resumed, resumeActions);
            }
            if (pid <= 0)
                ArmEarlyInjectionProbe();
            else if (!IsEarlyInjectionProcessName(processName))
                StopEarlyInjectionProbe();
            UpdateHookVisibility();
            UpdateInGameAvailability();
            if (pid > 0)
                Log.Information("HookOverlay: target PID {pid} is '{process}'", pid, processName);
            PublishStatus();
        }

        private void OnFrameRow(string[] row)
        {
            if (row == null || _processIdColumnIndex >= row.Length || _runtimeColumnIndex >= row.Length)
                return;
            if (!int.TryParse(row[_processIdColumnIndex], NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int pid) || pid <= 0)
                return;

            string runtime = row[_runtimeColumnIndex]?.Trim();
            if (string.IsNullOrEmpty(runtime)) return;

            // A process may present through more than one runtime (CS2: DXGI and Other). The
            // target's runtime is the one most of its presents use (PresentRuntimeTracker), not
            // the latest row's: following every row flipped it in bursts of up to 26 per second.
            PresentRuntimeObservation observation;
            string currentRuntime;
            lock (_stateGate)
            {
                if (pid != _currentPid) return;
                ulong now = HookStatusProbe.CurrentTickCount;
                _lastTargetFrameRowTickMs = now;
                observation = _runtimeTracker.Observe(runtime, (long)now);
                if (observation == PresentRuntimeObservation.Changed)
                    _currentRuntime = _runtimeTracker.Runtime;
                currentRuntime = _currentRuntime;
            }
            bool runtimeChanged = observation == PresentRuntimeObservation.Changed;
            if (runtimeChanged)
            {
                UpdateHookVisibility();
                UpdateInGameAvailability();
                RefreshTargetPolicy(pid);
            }
            else if (observation == PresentRuntimeObservation.AnotherRuntimeSeen)
            {
                Log.Information("HookOverlay: target PID {pid} also presents through {runtime}; the overlay follows {current}, the runtime of most of its presents",
                    pid, runtime, currentRuntime);
            }
            if (IsDxgiRuntime(currentRuntime))
            {
                // Logged with any renderer: a support log must not read as an injection while the
                // in-game overlay is not selected.
                if (runtimeChanged)
                    Log.Information(_enabled
                        ? "HookOverlay: target PID {pid} runtime {runtime} -> DXGI hook"
                        : "HookOverlay: target PID {pid} runtime {runtime} -> no injection, the in-game overlay is not selected",
                        pid, currentRuntime);
                // Only the rows of the DXGI swapchain, as before the runtime was tracked.
                if (_enabled && IsDxgiRuntime(runtime)) TryInjectAsync(pid);
            }
            else if (runtimeChanged)
            {
                Log.Information("HookOverlay: target PID {pid} runtime {runtime} -> no DXGI injection", pid, currentRuntime);
            }
            if (runtimeChanged) PublishStatus();
        }

        /// <summary>
        /// True while PresentMon delivered a frame row of the selected PID within
        /// <see cref="HookCompatibilityVerdictClassifier.ProbeTargetPresentRecentMs"/>.
        /// </summary>
        internal bool HasRecentTargetFrames(ulong nowTickMs)
        {
            lock (_stateGate)
                return HookCompatibilityVerdictClassifier.IsTargetPresenting(
                    _lastTargetFrameRowTickMs, nowTickMs);
        }

        internal static bool IsDxgiRuntime(string runtime)
            => string.Equals(runtime, "DXGI", StringComparison.OrdinalIgnoreCase)
            || string.Equals(runtime, "D3D11", StringComparison.OrdinalIgnoreCase)
            || string.Equals(runtime, "D3D12", StringComparison.OrdinalIgnoreCase);

        internal static bool IsVulkanRuntime(string runtime)
            => string.Equals(runtime, "Vulkan", StringComparison.OrdinalIgnoreCase);

        internal static bool IsInGameUnavailable(bool hookEnabled, int processId,
            string runtime, string targetBlockReason = null, string nativeFallbackReason = null,
            bool targetProcessAlive = true)
            => GetInGameUnavailableReason(hookEnabled, processId, runtime,
                targetBlockReason, nativeFallbackReason, targetProcessAlive) != null;

        internal static string GetInGameUnavailableReason(bool hookEnabled, int processId,
            string runtime, string targetBlockReason = null, string nativeFallbackReason = null,
            bool targetProcessAlive = true)
        {
            if (!hookEnabled || !targetProcessAlive || processId <= 0 ||
                string.IsNullOrWhiteSpace(runtime) ||
                string.Equals(runtime, "<error>", StringComparison.OrdinalIgnoreCase))
                return null;

            if (!string.IsNullOrWhiteSpace(targetBlockReason))
                return $"in-game injection blocked ({targetBlockReason})";

            if (!string.IsNullOrWhiteSpace(nativeFallbackReason))
                return nativeFallbackReason;

            return !IsDxgiRuntime(runtime) && !IsVulkanRuntime(runtime)
                ? "unsupported by the in-game renderer"
                : null;
        }

        /// <summary>
        /// The hook-free renderer stands in for the in-game one only when the in-game overlay is
        /// unavailable for good in this process: the target policy refused the hook with a reason
        /// that asks for it (anti-cheat, blacklist), or the game presents through a runtime the
        /// in-game renderer cannot draw on (<see cref="RuntimeRequestsHookFreeFallback"/>). An
        /// in-game overlay that merely failed leaves the game without an overlay.
        /// </summary>
        internal static bool IsHookFreeFallback(string inGameUnavailableReason,
            string targetBlockReason, string runtime)
            => inGameUnavailableReason != null &&
               (HookTargetPolicy.RequestsHookFreeFallback(targetBlockReason) ||
                RuntimeRequestsHookFreeFallback(runtime));

        /// <summary>
        /// Direct3D 9: neither the hook nor the Vulkan layer draws on it. PresentMon's "Other"
        /// does not qualify, Vulkan titles that present outside DXGI report it too, and the layer
        /// draws for the target PID whatever PresentMon reports.
        /// </summary>
        internal static bool RuntimeRequestsHookFreeFallback(string runtime)
            => string.Equals(runtime, "D3D9", StringComparison.OrdinalIgnoreCase);

        // Anti-cheat, blacklist or Direct3D 9: the in-game renderer can never draw in the process
        // and the hook-free renderer draws instead. Blocked, because injection was deliberately not
        // attempted.
        internal static HookOverlayStatus CreateHookFreeFallbackStatus(int processId,
            string runtime, bool visible, string unavailableReason)
            => new HookOverlayStatus(
                visible ? EHookOverlayStatus.Blocked : EHookOverlayStatus.Hidden,
                processId, runtime,
                $"PID {processId}, {runtime}: {unavailableReason}; " +
                (visible ? "the hook-free overlay is shown instead." :
                    "the hook-free overlay stands in while the overlay is on."));

        // The selected renderer is the only one that draws: an in-game overlay that cannot run
        // leaves the game without an overlay instead of switching to the hook-free renderer,
        // unless it can never draw in the process (IsHookFreeFallback).
        internal static HookOverlayStatus CreateInGameUnavailableStatus(int processId,
            string runtime, bool visible, string unavailableReason = null)
        {
            string reason = string.IsNullOrWhiteSpace(unavailableReason)
                ? "unsupported by the in-game renderer"
                : unavailableReason;
            return new HookOverlayStatus(
                visible ? EHookOverlayStatus.Unavailable : EHookOverlayStatus.Hidden,
                processId, runtime,
                $"PID {processId}, {runtime}: {reason}; the in-game overlay is unavailable.");
        }

        internal static bool HasHookStatusTimedOut(bool injectionSucceeded,
            ulong injectionSucceededTickMs, ulong lastNativeStatusTickMs,
            bool hasNativeStatus, ulong nowTickMs)
        {
            if (!injectionSucceeded || hasNativeStatus) return false;

            ulong referenceTickMs = lastNativeStatusTickMs > 0
                ? lastNativeStatusTickMs
                : injectionSucceededTickMs;
            if (referenceTickMs == 0 || nowTickMs < referenceTickMs) return false;

            return nowTickMs - referenceTickMs >= HookHandshakeTimeoutMs;
        }

        internal static bool ResolveForeignPresenterActivity(bool previousActivity,
            bool hasNativeStatus, bool reportedActivity)
        {
            // A missing status sample carries no new information. Once the native hook reports
            // again, however, its flag is the current authoritative state and must clear as well
            // as set; latching `true` makes an in-game FG toggle impossible to recover from.
            return hasNativeStatus ? reportedActivity : previousActivity;
        }

        internal static bool ShouldRememberEarlyInjectionTarget(
            bool previousRequirement, bool hasNativeStatus,
            bool reportedRequirement)
        {
            // Learn once on the native transition that proves attachment missed a required API
            // call. Module presence alone is deliberately insufficient: it says nothing about
            // whether XeSS-FG owns the presenting swapchain or whether the queue was captured.
            return hasNativeStatus && reportedRequirement && !previousRequirement;
        }

        internal static string ResolveLearnedEarlyInjectionGateModule(
            string presenterEvidenceModule)
        {
            // D3D12 is a graphics-readiness precursor for XeSS-FG and is mapped before the
            // optional runtime. Reusing libxess_fg.dll as the gate merely repeats the queue miss
            // in titles that load and initialize XeSS in one uninterrupted startup path.
            return string.Equals(presenterEvidenceModule, "libxess_fg.dll",
                StringComparison.OrdinalIgnoreCase)
                ? "d3d12.dll"
                : presenterEvidenceModule;
        }

        /// <summary>
        /// True once an armed native hook has waited for its first DXGI Present for longer than
        /// <see cref="HookFirstPresentTimeoutMs"/>. This is a separate phase from renderer
        /// initialization: a late first Present still receives the full renderer-ready window.
        /// </summary>
        internal static bool HasFirstPresentTimedOut(ulong waitingSinceTickMs,
            ulong nowTickMs)
        {
            if (waitingSinceTickMs == 0 || nowTickMs < waitingSinceTickMs)
                return false;

            return nowTickMs - waitingSinceTickMs >= HookFirstPresentTimeoutMs;
        }

        /// <summary>
        /// True once the injected hook has reported <see cref="EHookOverlayStatus.Initializing"/>
        /// uninterruptedly for longer than <see cref="HookRendererReadyTimeoutMs"/>. Present
        /// activity is live at that point, so the renderer is not going to come up — typically
        /// because the hook landed in a process whose swapchain another renderer owns.
        /// </summary>
        internal static bool HasRendererInitializationStalled(ulong initializingSinceTickMs,
            ulong nowTickMs)
        {
            if (initializingSinceTickMs == 0 || nowTickMs < initializingSinceTickMs)
                return false;

            return nowTickMs - initializingSinceTickMs >= HookRendererReadyTimeoutMs;
        }

        private void UpdateInGameAvailability()
        {
            lock (_availabilityGate)
            {
                if (_disposed) return;

                bool unavailable;
                bool fallback;
                bool fallbackChanged;
                int pid;
                string runtime;
                string reason;
                lock (_stateGate)
                {
                    pid = _currentPid;
                    runtime = _currentRuntime;
                    reason = GetInGameUnavailableReason(_enabled, pid, runtime,
                        _targetBlockReason, _vulkanFallbackReason ?? _nativeFallbackReason,
                        targetProcessAlive: pid > 0 && IsProcessAlive(pid));
                    unavailable = reason != null;
                    fallback = IsHookFreeFallback(reason, _targetBlockReason, runtime);
                    bool reasonChanged = !string.Equals(reason, _inGameUnavailableReason,
                        StringComparison.Ordinal);
                    fallbackChanged = fallback != _hookFreeFallbackActive;
                    if (unavailable == _inGameUnavailable && !reasonChanged && !fallbackChanged) return;
                    _inGameUnavailable = unavailable;
                    _inGameUnavailableReason = reason;
                    _hookFreeFallbackActive = fallback;
                }

                Log.Information(
                    "HookOverlay: in-game overlay {state} for pid {pid} (runtime {runtime}, reason {reason})",
                    unavailable ? "unavailable" : "available", pid,
                    string.IsNullOrWhiteSpace(runtime) ? "unknown" : runtime,
                    string.IsNullOrWhiteSpace(reason) ? "none" : reason);
                if (fallbackChanged)
                {
                    if (fallback)
                        Log.Information("HookOverlay: the hook-free overlay stands in for pid {pid}", pid);
                    else
                        Log.Information("HookOverlay: the hook-free overlay no longer stands in for pid {pid}", pid);
                    _hookFreeFallbackStream.OnNext(fallback);
                }
                UpdateHookVisibility();
                ReportHostState();
            }
        }

        private void ReportHostState()
        {
            if (_profileReports?.IsEnabled != true) return;
            int pid;
            string runtime, source, reason;
            lock (_stateGate)
            {
                pid = _currentPid;
                runtime = _currentRuntime;
                reason = _inGameUnavailableReason;
                source = !_inGameUnavailable ? "none" :
                    !string.IsNullOrEmpty(_targetBlockReason) ? "target-policy" :
                    !string.IsNullOrEmpty(_vulkanFallbackReason) ? "vulkan" :
                    !string.IsNullOrEmpty(_nativeFallbackReason) ? "native" : "runtime";
            }
            _profileReports.ObserveHost(pid, runtime, _appConfiguration.IsOverlayActive, source, reason);
        }

        internal static bool ShouldUseVulkanStatus(string runtime, bool hasVulkanStatus,
            long vulkanHeartbeatAgeMs, bool hasDxgiStatus, bool dxgiTransitionStarted)
        {
            if (IsVulkanRuntime(runtime)) return true;
            if (!IsDxgiRuntime(runtime) || !hasVulkanStatus) return false;

            return vulkanHeartbeatAgeMs >= 0 &&
                ((ulong)vulkanHeartbeatAgeMs <= HookStatusProbe.HeartbeatStaleAfterMs ||
                 (!hasDxgiStatus && !dxgiTransitionStarted));
        }

        private void TryInjectAsync(int pid)
        {
            // The target policy gates the resident hook's visibility as well as injection, so it
            // stays current for the whole session — an anti-cheat module that appears later must
            // still hide the overlay. Rows only read its cached verdict; it scans the game in the
            // background (HookTargetPolicyCache) and reports a change to OnTargetVerdictChanged.
            // Everything below only serves injection and is dead once that is settled.
            if (!RefreshTargetPolicy(pid)) return;
            if (IsInjectionAttemptBlocked(pid)) return;
            if (!RefreshVulkanInjectionGate(pid)) return;
            if (!RefreshForeignOverlayGate(pid)) return;
            if (!TryReserveInjection(pid)) return;
            HookCompatibilityStage stage = ResolveStage(pid, HookAttachMode.Late);
            if (stage == null)
            {
                // Every stage failed for this title on this hook build. Keep the reservation so
                // the frame rows stop re-planning; the session runs without an overlay and the
                // status says how to probe again.
                SetExhaustedFallback(pid);
                return;
            }
            if (IsEarlyInjectionProcessName(_currentProcessName))
                StopEarlyInjectionProbe();
            TimeSpan compatibilityDelay;
            lock (_gate)
            {
                compatibilityDelay = _compatibilityDelay.GetRemainingDelay(pid,
                    stage.InjectionDelay);
            }
            SetInjectionStatus(pid, inProgress: true, succeeded: false, error: null);
            SetInjectionDelayStatus(pid, stage, compatibilityDelay);

            Task.Run(async () =>
            {
                try
                {
                    if (!IsInjectionStillEligible(pid))
                    {
                        ReleaseInjectionReservation(pid);
                        return;
                    }
                    // The detection can briefly hold a stale PID; skip if the process is gone.
                    if (!IsProcessAlive(pid))
                    {
                        ReleaseInjectionReservation(pid);
                        return;
                    }

                    if (compatibilityDelay > TimeSpan.Zero)
                    {
                        Log.Information(
                            "HookOverlay: compatibility stage {stage} delays injection into pid {pid} by {delaySeconds:0.#} s",
                            stage.DisplayName, pid, compatibilityDelay.TotalSeconds);
                        await Task.Delay(compatibilityDelay).ConfigureAwait(false);
                        ClearInjectionDelayStatus(pid);
                        if (!IsInjectionStillEligible(pid) || !IsProcessAlive(pid))
                        {
                            ReleaseInjectionReservation(pid);
                            return;
                        }
                    }

                    // Pick the DLL by the TARGET's bitness. HookInjector handles both targets from
                    // this x64 process by resolving LoadLibraryW inside the corresponding target.
                    if (!HookInjector.TryGetIsWow64(pid, out bool isWow64, out string bitError))
                    {
                        TimeSpan retryDelay = RegisterInjectionFailure(pid, bitError);
                        Log.Warning(
                            "HookOverlay: cannot determine bitness of pid {pid} — {error}; retry in {retrySeconds:0.#} s",
                            pid, bitError, retryDelay.TotalSeconds);
                        return;
                    }

                    string arch = isWow64 ? "x86" : "x64";
                    string sourceDll = isWow64 ? _dllPathX86 : _dllPath;
                    if (string.IsNullOrEmpty(sourceDll) || !File.Exists(sourceDll))
                    {
                        string failure = $"{arch} hook DLL not found at '{sourceDll}'";
                        TimeSpan retryDelay = RegisterInjectionFailure(pid, failure);
                        Log.Warning(
                            "HookOverlay: cannot inject into {arch} pid {pid} — {dll} not found (looked at '{path}'); retry in {retrySeconds:0.#} s",
                            arch, pid, HookDllName, sourceDll, retryDelay.TotalSeconds);
                        return;
                    }

                    // Inject a per-version COPY, never the staged DLL itself: a game LoadLibrary's (and
                    // locks) whatever file it loads, so loading the staged DLL directly would lock it and
                    // block CapFrameX builds/updates while an injected game runs. The copy lives under
                    // LocalAppData\hook\<arch>\, named by content hash, so a new build gets a new file and
                    // never collides with a copy a running game still holds.
                    string injectable = PrepareInjectableCopy(sourceDll, arch);
                    if (injectable == null)
                    {
                        TimeSpan retryDelay = RegisterInjectionFailure(pid,
                            $"could not prepare an injectable {arch} hook DLL");
                        Log.Warning(
                            "HookOverlay: could not prepare an injectable {arch} copy of {dll}; retry in {retrySeconds:0.#} s",
                            arch, HookDllName, retryDelay.TotalSeconds);
                        return;
                    }

                    string error;
                    // A current verdict right before LoadLibrary, not the cached one.
                    if (!RefreshTargetPolicy(pid, evaluateNow: true))
                    {
                        ReleaseInjectionReservation(pid);
                        return;
                    }
                    // Re-read immediately before LoadLibrary. Vulkan may have claimed the process
                    // after the runtime was detected but while the injectable copy was prepared.
                    if (!RefreshVulkanInjectionGate(pid, forceProbe: true))
                    {
                        ReleaseInjectionReservation(pid);
                        return;
                    }
                    if (!IsInjectionStillEligible(pid))
                    {
                        ReleaseInjectionReservation(pid);
                        return;
                    }
                    if (!TryPublishStage(pid, stage, out string compatibilityError))
                    {
                        TimeSpan retryDelay = RegisterInjectionFailure(pid,
                            compatibilityError);
                        Log.Warning(
                            "HookOverlay: compatibility configuration for pid {pid} failed — {error}; retry in {retrySeconds:0.#} s",
                            pid, compatibilityError, retryDelay.TotalSeconds);
                        return;
                    }
                    if (!IsInjectionStillEligible(pid))
                    {
                        ReleaseInjectionReservation(pid);
                        return;
                    }
                    bool ok = HookInjector.TryInject(pid, injectable, out error);

                    if (ok)
                    {
                        RegisterInjectionSuccess(pid);
                        if (IsEarlyInjectionProcessName(_currentProcessName))
                            ArmEarlyInjectionProbeAfterExit(pid);
                        Log.Information("HookOverlay: injected {dll} ({arch}) into pid {pid}", HookDllName, arch, pid);
                    }
                    else
                    {
                        TimeSpan retryDelay = RegisterInjectionFailure(pid, error);
                        Log.Warning(
                            "HookOverlay: injection into {arch} pid {pid} failed — {error}; retry in {retrySeconds:0.#} s",
                            arch, pid, error, retryDelay.TotalSeconds);
                    }
                }
                catch (Exception ex)
                {
                    TimeSpan retryDelay = RegisterInjectionFailure(pid, ex.Message);
                    Log.Error(ex,
                        "HookOverlay: unexpected error injecting into pid {pid}; retry in {retrySeconds:0.#} s",
                        pid, retryDelay.TotalSeconds);
                }
            });
        }

        private bool IsInjectionStillEligible(int pid)
        {
            return !_disposed && _enabled && pid == _currentPid &&
                IsDxgiRuntime(_currentRuntime);
        }

        /// <summary>
        /// Plans the stage ladder for <paramref name="pid"/> from its pre-injection evidence,
        /// the shipped catalog and the learned store, installs the session for it, and returns
        /// the stage to inject with — or null when the learned profile says every stage already
        /// failed on this hook build.
        /// </summary>
        private HookCompatibilityStage ResolveStage(int pid, HookAttachMode attachMode)
        {
            // PresentMon's runtime belongs to the overlay target; a late attach through the early
            // path may reach another process.
            string runtime = attachMode == HookAttachMode.Late && pid == _currentPid
                ? _currentRuntime
                : null;
            HookTargetEvidence evidence = HookTargetEvidenceProbe.Probe(pid, runtime, attachMode);
            HookCompatibilityProfileCatalog.TryGetForProcess(pid,
                out HookCompatibilityProfile catalog, _compatibilityProfiles);
            HookLearnedProfileEntry learned = null;
            string processName = null;
            if (TryReadProcessIdentity(pid, out processName, out string gamePath) &&
                !_learnedStore.TryGet(processName, evidence.Signature, out learned) &&
                attachMode == HookAttachMode.Early &&
                !_learnedStore.TryGetByEarlySignature(processName, evidence.Signature,
                    out learned))
            {
                learned = SelectEarlyInjectionEntry(_learnedStore.GetForExecutable(processName),
                    _hookBuildHash.Value);
            }

            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Plan(evidence,
                catalog, learned, _hookBuildHash.Value, _autoCompatibility);
            var session = new HookCompatibilityProbeSession(pid, plan);
            if (_profileReports?.IsEnabled == true)
            {
                _profileReports.Begin(pid, processName, gamePath,
                    HookInjector.TryGetIsWow64(pid, out bool reportWow64, out _) && reportWow64 ? _dllPathX86 : _dllPath,
                    _hookBuildHash.Value, runtime, attachMode.ToString(),
                    HookProfileReportService.Profile(plan.StartStage, evidence.Signature, plan.Ladder));
            }
            lock (_stateGate)
            {
                _parkedProbeSessions.Remove(pid);
                if (WaitsForSelection(pid, _currentPid))
                {
                    // An early injection while another process is selected, and every injection
                    // before PresentMon selected anything. The early path reaches games that ran
                    // before CapFrameX started, and starting it often minimizes them; on
                    // 2026-10-25 Metro presented 100 s later and its first sample failed the stage.
                    _parkedProbeSessions.Park(session, 0);
                }
                else
                {
                    if (_probeSession != null && _probeSession.ProcessId != pid)
                        _parkedProbeSessions.Park(_probeSession, _probeRearmCount);
                    _probeSession = session;
                    _probeEvidenceSignature = evidence.Signature;
                    _probeStandDownSinceTickMs = 0;
                    _nextEvidenceRescanTickMs = 0;
                    _evidenceRescanIntervalMs = 0;
                }
            }

            HookCompatibilityStage stage = plan.StartStage;
            Log.Information(
                "HookOverlay: compatibility plan for pid {pid} ('{process}', {attach} attach) — evidence [{evidence}], signature {signature}; " +
                "stage {index}/{count} {stage}; {reason}",
                pid, processName ?? _currentProcessName ?? "unknown", attachMode,
                evidence.Describe(), evidence.Signature,
                plan.IsEmpty ? 0 : plan.StartIndex + 1, plan.Ladder.Count,
                stage == null ? "none" : $"{stage.DisplayName} [{stage.Source}]", plan.Reason);
            return stage;
        }

        private void SetExhaustedFallback(int pid)
        {
            string reason;
            lock (_stateGate)
            {
                if (pid != _currentPid) return;
                reason = _probeSession?.Plan.Reason ??
                    "every compatibility stage failed for this title";
                _nativeFallbackReason = reason;
            }
            Log.Warning(
                "HookOverlay: in-game renderer unusable for pid {pid} ('{process}', {reason}); the in-game overlay stays off",
                pid, _currentProcessName ?? "unknown", reason);
            UpdateInGameAvailability();
            PublishStatus();
        }

        // The session decided; make it so. Runs outside _stateGate: store writes, the stand-down
        // reason and the status publication all take their own locks.
        private void ExecuteProbeActions(int pid, HookCompatibilityProbeSession session,
            IReadOnlyList<HookProbeAction> actions)
        {
            if (session == null || actions == null || actions.Count == 0) return;
            foreach (HookProbeAction action in actions)
            {
                try
                {
                    _profileReports?.Action(pid, session, action);
                    switch (action.Kind)
                    {
                        case HookProbeActionKind.LogVerdict:
                            // Every pause, resize or swapchain replacement reconfirms the route.
                            Log.Write(action.Reconfirmation ? LogEventLevel.Debug : LogEventLevel.Information,
                                "HookOverlay: compatibility stage {index}/{count} ({stage}) for pid {pid} ('{process}') ended with {verdict}: {detail}",
                                session.StageNumber, session.StageCount,
                                action.Stage?.DisplayName ?? "none", pid,
                                _currentProcessName ?? "unknown", action.Verdict,
                                HookCompatibilityVerdictClassifier.DescribeVerdict(
                                    action.Verdict, session.LastSnapshot, 1));
                            break;
                        case HookProbeActionKind.Learn:
                            RecordStageOutcome(pid, session, action.Stage, verified: true,
                                pending: null, exhausted: false, verdict: "Success",
                                detail: null, skipUnchanged: action.Reconfirmation);
                            break;
                        case HookProbeActionKind.InvalidateVerification:
                            RecordStageOutcome(pid, session, action.Stage, verified: false,
                                pending: null, exhausted: false, verdict: action.Verdict.ToString(),
                                detail: null, countAttempt: false);
                            break;
                        case HookProbeActionKind.ScheduleRestart:
                            RecordStageOutcome(pid, session, session.CurrentStage,
                                verified: false, pending: action.Stage, exhausted: false,
                                verdict: action.Verdict.ToString(), detail: action.Reason);
                            if (action.Stage != null && action.Stage.RequiresEarlyInjection)
                                AddLearnedEarlyInjectionTarget(pid, action.Stage);
                            ArmEarlyInjectionProbeAfterExit(pid);
                            break;
                        case HookProbeActionKind.GiveUp:
                            RecordStageOutcome(pid, session, session.CurrentStage,
                                verified: false, pending: null, exhausted: action.Exhausted,
                                verdict: action.Verdict.ToString(), detail: action.Reason);
                            break;
                        case HookProbeActionKind.SetFallback:
                            SetNativeFallbackReason(pid, action.Reason);
                            break;
                        case HookProbeActionKind.SetPollInterval:
                            SetStatusPollInterval(action.PollIntervalMs);
                            break;
                        case HookProbeActionKind.EscalateLive:
                            Log.Information(
                                "HookOverlay: escalating pid {pid} ('{process}') live to compatibility stage {index}/{count} ({stage})",
                                pid, _currentProcessName ?? "unknown", session.StageNumber,
                                session.StageCount, action.Stage?.DisplayName ?? "none");
                            break;
                        case HookProbeActionKind.PublishStage:
                            if (!TryPublishStage(pid, action.Stage, out string publishError))
                            {
                                Log.Warning(
                                    "HookOverlay: could not publish compatibility stage {stage} for pid {pid} — {error}",
                                    action.Stage?.DisplayName ?? "none", pid, publishError);
                            }
                            break;
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "HookOverlay: compatibility action {action} for pid {pid} failed",
                        action.Kind, pid);
                }
            }
        }

        private void SetNativeFallbackReason(int pid, string reason)
        {
            bool changed;
            lock (_stateGate)
            {
                if (pid != _currentPid) return;
                changed = !string.Equals(reason, _nativeFallbackReason, StringComparison.Ordinal);
                _nativeFallbackReason = reason;
            }
            if (!changed) return;
            if (!string.IsNullOrWhiteSpace(reason))
            {
                Log.Warning(
                    "HookOverlay: in-game renderer unusable for pid {pid} ('{process}', {reason}); the in-game overlay stays off",
                    pid, _currentProcessName ?? "unknown", reason);
            }
            else
            {
                Log.Information(
                    "HookOverlay: native status healthy for pid {pid}; the in-game overlay may draw again",
                    pid);
            }
            UpdateInGameAvailability();
        }

        private void RecordStageOutcome(int pid, HookCompatibilityProbeSession session,
            HookCompatibilityStage stage, bool verified, HookCompatibilityStage pending,
            bool exhausted, string verdict, string detail, bool countAttempt = true,
            bool skipUnchanged = false)
        {
            if (!TryReadTargetIdentity(pid, out string processName, out string executablePath))
            {
                Log.Debug("HookOverlay: not recording the compatibility outcome for pid {pid}; its identity is unavailable",
                    pid);
                return;
            }
            // Re-scan now that every runtime the title uses is resident; the plan-time scan of an
            // early attach saw only the gate module.
            HookTargetEvidence planned = session.Evidence;
            HookTargetEvidence current = HookTargetEvidenceProbe.Probe(pid, _currentRuntime,
                planned.AttachMode);
            string signature = current.IsKnown ? current.Signature : planned.Signature;
            string earlySignature = planned.AttachMode == HookAttachMode.Early
                ? planned.Signature
                : null;
            string[] ladder = new string[session.Plan.Ladder.Count];
            for (int i = 0; i < ladder.Length; i++)
                ladder[i] = session.Plan.Ladder[i].DisplayName;

            // A late launch cannot take the early injection away from the entry it ran for.
            bool hasEntry = _learnedStore.TryGet(processName, signature,
                out HookLearnedProfileEntry known);
            if (hasEntry) stage = known.StageToRecord(stage, planned.AttachMode);

            if (skipUnchanged && stage != null && hasEntry &&
                known.RecordsVerifiedOutcome(stage, _hookBuildHash.Value, earlySignature, ladder))
            {
                Log.Debug("HookOverlay: learned profile for '{process}' ({signature}) already records stage {stage} as verified",
                    known.ExecutableName, signature, stage.DisplayName);
                return;
            }

            HookLearnedProfileEntry entry = _learnedStore.Upsert(processName, executablePath,
                signature, earlySignature, _hookBuildHash.Value, e =>
                {
                    if (stage != null) e.SetStage(stage);
                    e.Verified = verified;
                    // A late-loaded provider can invalidate the old ladder. Do not blacklist
                    // its new signature before a re-plan has tried the newly available routes.
                    e.Exhausted = exhausted &&
                        string.Equals(signature, planned.Signature, StringComparison.Ordinal);
                    e.SetPending(pending, detail);
                    e.LastVerdict = verdict;
                    e.LastVerdictDetail = detail;
                    if (countAttempt) e.Attempts++;
                    e.Ladder = ladder;
                });
            _profileReports?.ProfileOutcome(pid, entry);
            Log.Information(
                "HookOverlay: learned profile for '{process}' ({signature}) is now stage {stage}, verified {verified}, exhausted {exhausted}, pending {pending}",
                entry.ExecutableName, entry.EvidenceSignature, entry.ToStage().DisplayName,
                entry.Verified, entry.Exhausted, entry.PendingStage()?.DisplayName ?? "none");
        }

        private void AddLearnedEarlyInjectionTarget(int pid, HookCompatibilityStage stage)
        {
            if (!TryReadTargetIdentity(pid, out string processName, out string executablePath))
                return;
            var target = new EarlyInjectionTarget(processName, executablePath,
                stage.EarlyInjectionModule);
            bool added;
            lock (_gate)
            {
                string key = $"learned:{processName}";
                added = !_earlyInjectionTargets.ContainsKey(key);
                _earlyInjectionTargets[key] = target;
            }
            if (added)
            {
                Log.Warning(
                    "HookOverlay: learned early-injection target '{process}' at '{path}', gated by precursor '{gateModule}'; keep CapFrameX running and restart the game",
                    processName, executablePath, stage.EarlyInjectionModule);
            }
        }

        private void SetStatusPollInterval(int intervalMs)
        {
            if (intervalMs <= 0) return;
            _requestedPollIntervalMs = intervalMs;
            ApplyStatusPollInterval();
        }

        // The session asks for the probe cadence; a paused target is polled at the idle one
        // (HookCompatibilityProbeSession.EffectivePollIntervalMs). Called after every observation.
        private void ApplyStatusPollInterval()
        {
            HookCompatibilityProbeSession session = _probeSession;
            int requested = _requestedPollIntervalMs;
            int intervalMs = session != null && session.ProcessId == _currentPid
                ? HookCompatibilityProbeSession.EffectivePollIntervalMs(requested,
                    session.Observing, session.LastVerdict)
                : requested;
            if (intervalMs == _statusPollIntervalMs) return;
            _statusPollIntervalMs = intervalMs;
            try
            {
                _statusTimer?.Change(intervalMs, intervalMs);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void AddConfiguredEarlyInjectionTargets()
        {
            bool added = false;
            lock (_gate)
            {
                foreach (HookCompatibilityProfile profile in
                    HookCompatibilityProfileCatalog.GetEarlyInjectionProfiles(_compatibilityProfiles))
                {
                    string processName = Path.GetFileNameWithoutExtension(
                        profile.ExecutableName);
                    if (string.IsNullOrWhiteSpace(processName)) continue;
                    string key = $"profile:{processName}";
                    if (_earlyInjectionTargets.ContainsKey(key)) continue;
                    _earlyInjectionTargets.Add(key,
                        new EarlyInjectionTarget(processName, executablePath: null,
                            profile.EarlyInjectionModule));
                    added = true;
                }
                // Learned entries whose next (or verified) stage needs the early path. The planner
                // re-verifies an entry of an older hook build from its stage, so a hook update
                // must keep the target as well.
                if (_autoCompatibility)
                {
                    foreach (HookLearnedProfileEntry entry in _learnedStore.Snapshot())
                    {
                        HookCompatibilityStage stage = HookCompatibilityStagePlanner
                            .LearnedStartStage(entry, _hookBuildHash.Value);
                        if (stage == null || !stage.RequiresEarlyInjection) continue;
                        string key = $"learned:{entry.ExecutableName}";
                        if (_earlyInjectionTargets.ContainsKey(key)) continue;
                        _earlyInjectionTargets.Add(key,
                            new EarlyInjectionTarget(entry.ExecutableName,
                                entry.ExecutablePath, stage.EarlyInjectionModule));
                        added = true;
                    }
                }
            }
            if (added) ArmEarlyInjectionProbe();
        }

        private void ArmEarlyInjectionProbe()
            => ArmEarlyInjectionProbe(TimeSpan.Zero);

        private void ArmEarlyInjectionProbe(TimeSpan delay)
        {
            if (_disposed || !_enabled) return;
            lock (_gate)
            {
                if (_earlyInjectionTargets.Count == 0) return;
            }
            double delayMs = Math.Max(0, delay.TotalMilliseconds);
            int dueTimeMs = delayMs >= int.MaxValue
                ? int.MaxValue
                : (int)Math.Ceiling(delayMs);
            Interlocked.Exchange(ref _earlyInjectionIdleTicks, 0);
            try
            {
                _earlyInjectionTimer.Change(dueTimeMs, EarlyInjectionPollMs);
            }
            catch (ObjectDisposedException)
            {
                // A status callback can finish concurrently with manager disposal.
            }
        }

        private void StopEarlyInjectionProbe()
        {
            try
            {
                _earlyInjectionTimer.Change(Timeout.Infinite, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        /// <summary>
        /// Subscribes to process creation so the fast probe only has to run while a target is
        /// actually starting. Win32_ProcessStartTrace is ETW-backed and delivers an event per
        /// process start; unlike __InstanceCreationEvent it does not poll internally, so waiting
        /// costs nothing. Failure is deliberately non-fatal: the initial fast probe still runs
        /// for a bounded startup window, then stands down instead of polling forever.
        /// </summary>
        private void StartProcessStartWatcher()
        {
            if (_disposed || !_enabled || _processStartWatcher != null) return;
            lock (_gate)
            {
                if (_earlyInjectionTargets.Count == 0) return;
            }
            try
            {
                var watcher = new ManagementEventWatcher(CreateProcessStartTraceQuery());
                watcher.EventArrived += OnProcessStarted;
                watcher.Start();
                _processStartWatcher = watcher;
            }
            catch (Exception ex)
            {
                _processStartWatcher = null;
                Log.Debug(ex, "HookOverlay: process start subscription unavailable, " +
                    "early-injection fast probe will stop after its bounded startup window");
            }
        }

        internal static WqlEventQuery CreateProcessStartTraceQuery()
            => new WqlEventQuery(ProcessStartTraceQuery);

        private void StopProcessStartWatcher()
        {
            ManagementEventWatcher watcher = _processStartWatcher;
            _processStartWatcher = null;
            if (watcher == null) return;
            try
            {
                watcher.EventArrived -= OnProcessStarted;
                watcher.Stop();
                watcher.Dispose();
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "HookOverlay: process start subscription teardown failed");
            }
        }

        private void OnProcessStarted(object sender, EventArrivedEventArgs e)
        {
            if (_disposed || !_enabled) return;
            try
            {
                // Win32_ProcessStartTrace reports the image name including its extension, while
                // the targets are keyed the way Process.ProcessName reports them - without it.
                string processName = e.NewEvent?["ProcessName"] as string;
                if (string.IsNullOrWhiteSpace(processName)) return;
                if (!IsEarlyInjectionProcessName(
                        Path.GetFileNameWithoutExtension(processName)))
                    return;
                Interlocked.Exchange(ref _earlyInjectionIdleTicks, 0);
                ArmEarlyInjectionProbe();
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "HookOverlay: process start event handling failed");
            }
        }

        private void ArmEarlyInjectionProbeAfterExit(int pid)
        {
            if (pid <= 0) return;
            Task.Run(async () =>
            {
                try
                {
                    using (var process = Process.GetProcessById(pid))
                    {
                        if (!process.HasExited)
                            await process.WaitForExitAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is ArgumentException ||
                                           ex is InvalidOperationException ||
                                           ex is System.ComponentModel.Win32Exception ||
                                           ex is NotSupportedException)
                {
                    // A missing process already satisfies the condition; arm below.
                }
                ArmEarlyInjectionProbe();
            });
        }

        private bool IsEarlyInjectionProcessName(string processName)
        {
            if (string.IsNullOrWhiteSpace(processName)) return false;
            lock (_gate)
            {
                foreach (EarlyInjectionTarget target in _earlyInjectionTargets.Values)
                {
                    if (string.Equals(target.ProcessName, processName,
                        StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        private void ProbeEarlyInjectionTargets()
        {
            if (_disposed || !_enabled ||
                Interlocked.Exchange(ref _earlyInjectionProbeActive, 1) != 0)
                return;
            try
            {
                var targets = new List<EarlyInjectionTarget>();
                lock (_gate)
                    targets.AddRange(_earlyInjectionTargets.Values);
                if (targets.Count == 0) return;

                // ONE snapshot for all targets. Process.GetProcessesByName does not filter in the
                // kernel: it takes a full NtQuerySystemInformation snapshot of every process AND
                // every thread on the system, materialises managed objects for all of them, and
                // only then compares the name. Calling it once per target multiplied that whole
                // cost by the target count, on every tick of a 25 ms timer -- measured at ~55% of
                // one core while merely waiting for a game that was not running.
                Process[] snapshot;
                try { snapshot = Process.GetProcesses(); }
                catch (Exception ex) when (ex is InvalidOperationException ||
                                           ex is System.ComponentModel.Win32Exception ||
                                           ex is NotSupportedException)
                {
                    return;
                }

                bool sawCandidate;
                try
                {
                    List<(Process Process, int Pid)> candidates =
                        SelectEarlyInjectionCandidates(snapshot,
                            process => process.ProcessName, process => process.Id,
                            IsEarlyInjectionProcessName, IsInjectionAttemptBlocked);
                    sawCandidate = candidates.Count > 0;
                    foreach ((Process process, int pid) in candidates)
                    {
                        if (!TryReadProcessIdentity(process, out string actualName,
                            out string actualPath))
                            continue;

                        foreach (EarlyInjectionTarget target in targets)
                        {
                            if (!IsEarlyInjectionTargetMatch(target.ProcessName,
                                    target.ExecutablePath, actualName, actualPath))
                                continue;
                            if (!IsEarlyInjectionGateSatisfied(pid, target, out _))
                                continue;
                            TryInjectEarlyAsync(pid, target);
                        }
                    }
                }
                finally
                {
                    foreach (Process process in snapshot) process.Dispose();
                }

                // Nothing to watch: let the fast timer stand down and leave the waiting to the
                // process-start subscription. This limit is unconditional because a failed WMI
                // subscription must never turn the 25-ms full process snapshot into an endless
                // CPU load. Early injection is unavailable until the subscription can be armed,
                // but the rest of the hook overlay keeps working normally.
                if (sawCandidate)
                {
                    Interlocked.Exchange(ref _earlyInjectionIdleTicks, 0);
                }
                else
                {
                    int idleTicks = Interlocked.Increment(ref _earlyInjectionIdleTicks);
                    if (!ShouldContinueFastEarlyInjectionProbe(sawCandidate, idleTicks))
                    {
                        Interlocked.Exchange(ref _earlyInjectionIdleTicks, 0);
                        StopEarlyInjectionProbe();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "HookOverlay: early-injection process probe failed");
            }
            finally
            {
                Interlocked.Exchange(ref _earlyInjectionProbeActive, 0);
            }
        }

        internal static bool ShouldContinueFastEarlyInjectionProbe(bool sawCandidate,
            int idleTicks)
            => sawCandidate || idleTicks < EarlyInjectionIdleTicksBeforeStandDown;

        /// <summary>
        /// The processes of one snapshot the probe can still act on: a target name whose PID is
        /// neither injected, reserved by an injection in flight, nor waiting out a retry backoff.
        /// Only these keep the 25 ms probe awake. Counting an injected game as well kept the
        /// probe from ever standing down while that game ran; a failed attempt re-arms the probe
        /// for its retry by itself.
        /// </summary>
        internal static List<(TProcess Process, int Pid)> SelectEarlyInjectionCandidates<TProcess>(
            IEnumerable<TProcess> snapshot, Func<TProcess, string> readName,
            Func<TProcess, int> readId, Func<string, bool> isTargetName,
            Func<int, bool> isInjectionAttemptBlocked)
        {
            var candidates = new List<(TProcess Process, int Pid)>();
            foreach (TProcess process in snapshot)
            {
                // Reject on the cheap name first: this discards every unrelated process
                // without opening it, so the expensive identity read of the caller runs only
                // for an actual candidate rather than once per (target, process) pair.
                string candidateName;
                try { candidateName = readName(process); }
                catch (Exception ex) when (ex is InvalidOperationException ||
                                           ex is NotSupportedException)
                {
                    continue;
                }
                if (!isTargetName(candidateName)) continue;

                int pid;
                try { pid = readId(process); }
                catch (InvalidOperationException) { continue; }
                if (isInjectionAttemptBlocked(pid)) continue;
                candidates.Add((process, pid));
            }
            return candidates;
        }

        private void TryInjectEarlyAsync(int pid, EarlyInjectionTarget target)
        {
            if (!IsEarlyInjectionStillEligible(pid, target) || !TryReserveInjection(pid))
                return;
            StopEarlyInjectionProbe();

            Task.Run(async () =>
            {
                try
                {
                    if (!IsEarlyInjectionStillEligible(pid, target))
                    {
                        ReleaseEarlyInjectionReservation(pid);
                        return;
                    }
                    // Do not inherit the normal two-second policy cache here. A newly created
                    // process may have produced a transient empty module snapshot a few
                    // milliseconds earlier; early injection has no seconds to spare.
                    HookTargetPolicy.Invalidate(pid);
                    if (!HookTargetPolicy.IsAllowed(pid, out string policyReason))
                    {
                        if (HookTargetPolicy.IsTransientStartupFailure(policyReason))
                        {
                            ReleaseEarlyInjectionReservation(pid);
                        }
                        else
                        {
                            TimeSpan retryDelay = RegisterEarlyInjectionFailure(pid,
                                $"early target policy check failed ({policyReason})");
                            Log.Warning(
                                "HookOverlay: early injection into pid {pid} deferred by target policy ({reason}); retry in {retrySeconds:0.#} s",
                                pid, policyReason ?? "unknown reason", retryDelay.TotalSeconds);
                        }
                        return;
                    }

                    HookAttachMode attach = ResolveEarlyPathAttachMode(TryReadProcessStartUtc(pid),
                        target.WatchedSinceUtc, _hookEnabledAtUtc);
                    HookCompatibilityStage stage = ResolveStage(pid, attach);
                    if (stage == null)
                    {
                        ReleaseEarlyInjectionReservation(pid);
                        return;
                    }
                    TimeSpan delay = stage.InjectionDelay;
                    if (delay > TimeSpan.Zero)
                    {
                        await Task.Delay(delay).ConfigureAwait(false);
                        if (!IsEarlyInjectionStillEligible(pid, target))
                        {
                            ReleaseEarlyInjectionReservation(pid);
                            return;
                        }
                    }

                    if (!HookInjector.TryGetIsWow64(pid, out bool isWow64,
                        out string bitError))
                    {
                        TimeSpan retryDelay = RegisterEarlyInjectionFailure(pid, bitError);
                        Log.Warning(
                            "HookOverlay: early injection could not determine bitness of pid {pid} — {error}; retry in {retrySeconds:0.#} s",
                            pid, bitError, retryDelay.TotalSeconds);
                        return;
                    }
                    string arch = isWow64 ? "x86" : "x64";
                    string sourceDll = isWow64 ? _dllPathX86 : _dllPath;
                    if (string.IsNullOrEmpty(sourceDll) || !File.Exists(sourceDll))
                    {
                        string failure = $"{arch} hook DLL not found at '{sourceDll}'";
                        TimeSpan retryDelay = RegisterEarlyInjectionFailure(pid, failure);
                        Log.Warning(
                            "HookOverlay: early injection into {arch} pid {pid} failed — {error}; retry in {retrySeconds:0.#} s",
                            arch, pid, failure, retryDelay.TotalSeconds);
                        return;
                    }
                    string injectable = PrepareInjectableCopy(sourceDll, arch);
                    if (injectable == null)
                    {
                        TimeSpan retryDelay = RegisterEarlyInjectionFailure(pid,
                            $"could not prepare an injectable {arch} hook DLL");
                        Log.Warning(
                            "HookOverlay: early injection could not prepare the {arch} hook for pid {pid}; retry in {retrySeconds:0.#} s",
                            arch, pid, retryDelay.TotalSeconds);
                        return;
                    }
                    if (!TryPublishStage(pid, stage, out string compatibilityError))
                    {
                        TimeSpan retryDelay = RegisterEarlyInjectionFailure(pid,
                            compatibilityError);
                        Log.Warning(
                            "HookOverlay: early compatibility configuration for pid {pid} failed — {error}; retry in {retrySeconds:0.#} s",
                            pid, compatibilityError, retryDelay.TotalSeconds);
                        return;
                    }
                    HookTargetPolicy.Invalidate(pid);
                    if (!IsEarlyInjectionStillEligible(pid, target))
                    {
                        ReleaseEarlyInjectionReservation(pid);
                        return;
                    }
                    if (!HookTargetPolicy.IsAllowed(pid, out policyReason))
                    {
                        if (HookTargetPolicy.IsTransientStartupFailure(policyReason))
                            ReleaseEarlyInjectionReservation(pid);
                        else
                            RegisterEarlyInjectionFailure(pid,
                                $"early target policy recheck failed ({policyReason})");
                        return;
                    }

                    bool ok = HookInjector.TryInject(pid, injectable, out string error);
                    if (ok)
                    {
                        RegisterInjectionSuccess(pid);
                        ArmEarlyInjectionProbeAfterExit(pid);
                        if (attach == HookAttachMode.Early)
                            Log.Information(
                                "HookOverlay: EARLY injected {dll} ({arch}) into pid {pid} ('{process}') after '{module}' was mapped and before runtime detection",
                                HookDllName, arch, pid, target.ProcessName,
                                target.RequiredModuleName);
                        else
                            Log.Information(
                                "HookOverlay: injected {dll} ({arch}) into the already running pid {pid} ('{process}') through the early path; it started before CapFrameX watched for it, so this is a late attach",
                                HookDllName, arch, pid, target.ProcessName);
                    }
                    else
                    {
                        TimeSpan retryDelay = RegisterEarlyInjectionFailure(pid, error);
                        Log.Warning(
                            "HookOverlay: early injection into {arch} pid {pid} failed — {error}; retry in {retrySeconds:0.#} s",
                            arch, pid, error, retryDelay.TotalSeconds);
                    }
                }
                catch (Exception ex)
                {
                    TimeSpan retryDelay = RegisterEarlyInjectionFailure(pid, ex.Message);
                    Log.Error(ex,
                        "HookOverlay: unexpected early-injection error for pid {pid}; retry in {retrySeconds:0.#} s",
                        pid, retryDelay.TotalSeconds);
                }
            });
        }

        private bool IsEarlyInjectionStillEligible(int pid, EarlyInjectionTarget target)
        {
            return !_disposed && _enabled && IsProcessAlive(pid) &&
                TryReadProcessIdentity(pid, out string processName,
                    out string executablePath) &&
                IsEarlyInjectionTargetMatch(target.ProcessName, target.ExecutablePath,
                    processName, executablePath) &&
                IsEarlyInjectionGateSatisfied(pid, target, out _);
        }

        private static bool IsEarlyInjectionGateSatisfied(int pid,
            EarlyInjectionTarget target, out string error)
        {
            error = null;
            if (target == null || string.IsNullOrWhiteSpace(target.RequiredModuleName))
            {
                error = "no safe early-injection module gate configured";
                return false;
            }
            return HookTargetPolicy.TryFindLoadedModule(pid,
                       target.RequiredModuleNames, out string loadedModule,
                       out error) &&
                !string.IsNullOrWhiteSpace(loadedModule);
        }

        internal static bool IsEarlyInjectionTargetMatch(string expectedProcessName,
            string expectedExecutablePath, string actualProcessName,
            string actualExecutablePath)
        {
            return !string.IsNullOrWhiteSpace(expectedProcessName) &&
                !string.IsNullOrWhiteSpace(actualExecutablePath) &&
                string.Equals(expectedProcessName, actualProcessName,
                    StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(expectedExecutablePath) ||
                 string.Equals(expectedExecutablePath, actualExecutablePath,
                     StringComparison.OrdinalIgnoreCase));
        }

        // Name and path of a running process cannot change. Process.MainModule enumerates the
        // game's modules, and the status timer, every reconfirmation and the Vulkan learning asked
        // for them again, so the target's are read once and forgotten with the target.
        private bool TryReadTargetIdentity(int pid, out string processName,
            out string executablePath)
        {
            lock (_identityGate)
            {
                if (pid > 0 && pid == _identityPid)
                {
                    processName = _identityName;
                    executablePath = _identityPath;
                    return true;
                }
            }
            if (!TryReadProcessIdentity(pid, out processName, out executablePath)) return false;
            lock (_identityGate)
            {
                if (pid == _currentPid)
                {
                    _identityPid = pid;
                    _identityName = processName;
                    _identityPath = executablePath;
                }
            }
            return true;
        }

        private void ForgetTargetIdentity()
        {
            lock (_identityGate)
            {
                _identityPid = 0;
                _identityName = null;
                _identityPath = null;
            }
        }

        private static bool TryReadProcessIdentity(int pid, out string processName,
            out string executablePath)
        {
            processName = null;
            executablePath = null;
            try
            {
                using (var process = Process.GetProcessById(pid))
                    return TryReadProcessIdentity(process, out processName,
                        out executablePath);
            }
            catch (Exception ex) when (ex is ArgumentException ||
                                       ex is InvalidOperationException ||
                                       ex is System.ComponentModel.Win32Exception ||
                                       ex is NotSupportedException)
            {
                return false;
            }
        }

        private static bool TryReadProcessIdentity(Process process,
            out string processName, out string executablePath)
        {
            processName = null;
            executablePath = null;
            try
            {
                processName = process.ProcessName;
                executablePath = process.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(processName) ||
                    string.IsNullOrWhiteSpace(executablePath))
                    return false;
                executablePath = Path.GetFullPath(executablePath);
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException ||
                                       ex is InvalidOperationException ||
                                       ex is System.ComponentModel.Win32Exception ||
                                       ex is NotSupportedException ||
                                       ex is IOException)
            {
                processName = null;
                executablePath = null;
                return false;
            }
        }

        private void SetInjectionDelayStatus(int pid, HookCompatibilityStage stage,
            TimeSpan delay)
        {
            if (stage == null || delay <= TimeSpan.Zero) return;
            ulong delayMs = (ulong)Math.Ceiling(delay.TotalMilliseconds);
            ulong now = HookStatusProbe.CurrentTickCount;
            lock (_stateGate)
            {
                if (pid != _currentPid) return;
                _injectionDelayUntilTickMs = now > ulong.MaxValue - delayMs
                    ? ulong.MaxValue
                    : now + delayMs;
                _injectionDelayProfile = stage.DisplayName;
            }
            PublishStatus();
        }

        private void ClearInjectionDelayStatus(int pid)
        {
            lock (_stateGate)
            {
                if (pid != _currentPid) return;
                _injectionDelayUntilTickMs = 0;
                _injectionDelayProfile = null;
            }
            PublishStatus();
        }

        // Publishes the stage to the hook: creates the channel before the first injection and
        // rewrites it (new sequence) for a live escalation. Always, even for flags None — a
        // version-2 hook needs the mapping to exist so a later stage change can reach it.
        private bool TryPublishStage(int pid, HookCompatibilityStage stage, out string error)
        {
            error = null;
            if (_disposed)
            {
                error = "hook overlay manager is disposed";
                return false;
            }
            NativeHookCompatibilityFlags flags = stage?.Flags ??
                NativeHookCompatibilityFlags.None;
            int stageIndex = 1;
            int stageCount = 1;
            bool probeActive = false;
            lock (_stateGate)
            {
                if (_probeSession != null && _probeSession.ProcessId == pid)
                {
                    stageIndex = _probeSession.StageNumber;
                    stageCount = _probeSession.StageCount;
                    probeActive = _probeSession.ProbingEnabled;
                }
            }
            int hostFlags = (_autoCompatibility ? HookCompatibilityChannel.HostFlagAutoCompatibility : 0) |
                HookCompatibilityChannel.HostFlagLiveEscalationAllowed;

            int sequence;
            lock (_gate)
            {
                if (_disposed)
                {
                    error = "hook overlay manager is disposed";
                    return false;
                }
                if (_compatibilityChannels.TryGetValue(pid, out HookCompatibilityChannel existing))
                {
                    if (!existing.TryPublish(flags, (int)(stage?.Id ?? 0), stageIndex, stageCount,
                        probeActive, hostFlags, out error))
                    {
                        error = $"could not republish native compatibility flags ({error})";
                        return false;
                    }
                    sequence = existing.Sequence;
                }
                else
                {
                    if (!HookCompatibilityChannel.TryCreate(pid, flags, (int)(stage?.Id ?? 0),
                        stageIndex, stageCount, probeActive, hostFlags,
                        out HookCompatibilityChannel channel, out error))
                    {
                        error = $"could not publish native compatibility flags ({error})";
                        return false;
                    }
                    _compatibilityChannels.Add(pid, channel);
                    sequence = channel.Sequence;
                }
            }

            Log.Information(
                "HookOverlay: compatibility stage {index}/{count} {stage} [{source}] published flags {flags} for pid {pid} (sequence {sequence})",
                stageIndex, stageCount, stage?.DisplayName ?? "none", stage?.Source ?? "none",
                flags, pid, sequence);
            return true;
        }

        private void DisposeCompatibilityChannelLocked(int pid)
        {
            if (!_compatibilityChannels.TryGetValue(pid,
                out HookCompatibilityChannel channel))
                return;
            _compatibilityChannels.Remove(pid);
            channel.Dispose();
        }

        private bool IsInjectionAttemptBlocked(int pid)
        {
            lock (_gate)
                return _injected.Contains(pid) || _injectionRetryBackoff.IsBlocked(pid);
        }

        private bool TryReserveInjection(int pid)
        {
            lock (_gate)
            {
                // Re-check the backoff inside the reservation lock. An earlier attempt can
                // fail between the fast check above and this point.
                if (_injected.Contains(pid) || _injectionRetryBackoff.IsBlocked(pid))
                    return false;

                _injected.Add(pid);
                return true;
            }
        }

        private void ReleaseInjectionReservation(int pid)
        {
            lock (_gate)
                _injected.Remove(pid);
            SetInjectionStatus(pid, inProgress: false, succeeded: false, error: null);
        }

        private void ReleaseEarlyInjectionReservation(int pid)
        {
            ReleaseInjectionReservation(pid);
            ArmEarlyInjectionProbe(TimeSpan.FromMilliseconds(EarlyInjectionPollMs));
        }

        private TimeSpan RegisterInjectionFailure(int pid, string error)
        {
            TimeSpan retryDelay;
            lock (_gate)
            {
                retryDelay = _injectionRetryBackoff.RecordFailure(pid);
                // Publish the retry deadline before releasing the reservation so a frame
                // cannot start another injection attempt in between.
                _injected.Remove(pid);
                _successfulInjections.Remove(pid);
            }
            // The retry plans a new session; a parked one describes no resident hook.
            lock (_stateGate) _parkedProbeSessions.Remove(pid);
            SetInjectionStatus(pid, inProgress: false, succeeded: false,
                error: string.IsNullOrWhiteSpace(error) ? "injection failed" : error);
            return retryDelay;
        }

        private TimeSpan RegisterEarlyInjectionFailure(int pid, string error)
        {
            TimeSpan retryDelay = RegisterInjectionFailure(pid, error);
            ArmEarlyInjectionProbe(retryDelay);
            return retryDelay;
        }

        private void RegisterInjectionSuccess(int pid)
        {
            lock (_gate)
            {
                _injectionRetryBackoff.Reset(pid);
                _successfulInjections.Add(pid);
            }
            SetInjectionStatus(pid, inProgress: false, succeeded: true, error: null);
            HookCompatibilityProbeSession session;
            IReadOnlyList<HookProbeAction> actions = null;
            lock (_stateGate)
            {
                session = _probeSession != null && _probeSession.ProcessId == pid
                    ? _probeSession
                    : _parkedProbeSessions.Find(pid);
                if (session != null)
                    actions = session.OnInjectionSucceeded(HookStatusProbe.CurrentTickCount);
            }
            ExecuteProbeActions(pid, session, actions);
        }

        private void SetInjectionStatus(int pid, bool inProgress, bool succeeded, string error)
        {
            lock (_stateGate)
            {
                if (pid != _currentPid) return;
                _injectionStatusPid = pid;
                _injectionInProgress = inProgress;
                _injectionSucceeded = succeeded;
                _lastInjectionError = error;
                if (succeeded)
                {
                    _injectionSucceededTickMs = HookStatusProbe.CurrentTickCount;
                    _lastNativeStatusTickMs = 0;
                    // A retried injection that now worked: the stage verdict decides from here.
                    if (_nativeFallbackReason != null &&
                        _nativeFallbackReason.StartsWith("in-game hook injection failed",
                            StringComparison.Ordinal))
                        _nativeFallbackReason = null;
                }
                else if (!inProgress)
                {
                    _injectionSucceededTickMs = 0;
                }
                if (!inProgress)
                {
                    _injectionDelayUntilTickMs = 0;
                    _injectionDelayProfile = null;
                }

                if (!string.IsNullOrWhiteSpace(error))
                    _nativeFallbackReason = $"in-game hook injection failed ({error})";
            }
            _profileReports?.Injection(pid, inProgress, succeeded, !string.IsNullOrWhiteSpace(error));
            UpdateInGameAvailability();
            PublishStatus();
        }

        private void UpdateNativeStatusFallback(int pid, bool hasNativeStatus,
            NativeHookStatusSnapshot native, EHookOverlayStatus? nativeState, ulong nowTickMs)
        {
            HookCompatibilityProbeSession session = null;
            IReadOnlyList<HookProbeAction> actions = null;
            string legacyReason = null;
            lock (_stateGate)
            {
                if (pid != _currentPid) return;

                if (hasNativeStatus)
                {
                    _lastNativeStatusTickMs = nowTickMs;
                    _earlyInjectionRequired =
                        (native.Flags & NativeHookStatusFlags.EarlyInjectionRequired) != 0;
                    // This is the hook's confirmed current presentation state, not a module or
                    // proxy-presence signal. Follow both transitions so turning FG off can leave
                    // the stand-down again; native-side confirmation prevents flapping.
                    _foreignPresenterActive = ResolveForeignPresenterActivity(
                        _foreignPresenterActive, hasNativeStatus,
                        (native.Flags & NativeHookStatusFlags.ForeignPresenter) != 0);
                }

                if (_probeSession != null && _probeSession.ProcessId == pid)
                {
                    // The session owns the stage clocks and every verdict; it hands back the
                    // fallback reason, the store writes and the poll cadence as actions.
                    session = _probeSession;
                    // A title PresentMon sees no frames from (still loading) gives an armed hook
                    // nothing to observe: the session pauses its clocks instead of failing the stage.
                    actions = session.Observe(hasNativeStatus, native, nativeState, nowTickMs,
                        HasRecentTargetFrames(nowTickMs));
                }
                else if (!hasNativeStatus && HasHookStatusTimedOut(_injectionSucceeded,
                    _injectionSucceededTickMs, _lastNativeStatusTickMs,
                    hasNativeStatus: false, nowTickMs))
                {
                    // An injection that predates any session (the process was already injected
                    // when this manager started) still gets the handshake timeout.
                    legacyReason = _lastNativeStatusTickMs > 0
                        ? $"native hook status was unavailable for more than {HookHandshakeTimeoutMs / 1000} seconds"
                        : $"native hook did not publish status within {HookHandshakeTimeoutMs / 1000} seconds after injection";
                }
            }

            if (legacyReason != null) SetNativeFallbackReason(pid, legacyReason);
            if (_profileReports?.IsEnabled == true)
                _profileReports.Observe(pid, hasNativeStatus, native, nativeState, nowTickMs,
                    _appConfiguration.IsOverlayActive, _inGameUnavailable);
            ReportHostState();
            ExecuteProbeActions(pid, session, actions);
            if (session != null) ApplyStatusPollInterval();
        }

        /// <summary>
        /// A verified stage can stop working when the game changes its frame-generation setup at
        /// runtime: another runtime takes over presentation and the hook stands down. The session
        /// monitors status-only changes itself; a newly loaded provider can also add routes its
        /// old ladder never contained. Re-scan after settlement and, if the signature changed, re-plan from the
        /// stage currently in effect and let the ordinary escalation take it from there.
        /// </summary>
        private void TryRearmProbeOnEvidenceChange(int pid, EHookOverlayStatus? nativeState,
            ulong nowTickMs)
        {
            HookCompatibilityProbeSession session;
            HookCompatibilityStage applied;
            string knownSignature;
            HookAttachMode attachMode;
            lock (_stateGate)
            {
                if (pid != _currentPid || !_autoCompatibility) return;
                session = _probeSession;
                if (session == null || session.ProcessId != pid || !session.ProbingEnabled ||
                    session.Plan.IsEmpty)
                    return;
                // A newly loaded provider can make a pending restart obsolete. Re-planning
                // still requires changed evidence and starts from the actually applied route.
                bool settled = CanRearmProbeForChangedEvidence(session.Settlement);
                if (!settled || nativeState == EHookOverlayStatus.Active)
                {
                    _probeStandDownSinceTickMs = 0;
                    _evidenceRescanIntervalMs = 0;
                    return;
                }
                if (_probeStandDownSinceTickMs == 0)
                {
                    _probeStandDownSinceTickMs = nowTickMs;
                    return;
                }
                if (nowTickMs - _probeStandDownSinceTickMs < ProbeRearmStandDownMs) return;
                if (nowTickMs < _nextEvidenceRescanTickMs) return;
                // 2, 4, 8, 16, then every 30 s while the stand-down lasts: a provider that takes
                // over presentation loads at the switch, which the first scans see.
                _evidenceRescanIntervalMs = NextEvidenceRescanIntervalMs(_evidenceRescanIntervalMs);
                _nextEvidenceRescanTickMs = nowTickMs + _evidenceRescanIntervalMs;
                if (_probeRearmCount >= MaxProbeRearmsPerProcess) return;
                applied = session.CurrentStage;
                knownSignature = _probeEvidenceSignature;
                attachMode = session.Evidence?.AttachMode ?? HookAttachMode.Late;
            }

            // A ToolHelp snapshot never runs under the state lock.
            HookTargetEvidence current = HookTargetEvidenceProbe.Probe(pid, _currentRuntime,
                attachMode);
            if (!current.IsKnown ||
                string.Equals(current.Signature, knownSignature, StringComparison.Ordinal))
                return;
            if (!TryReadTargetIdentity(pid, out string processName, out _)) return;

            HookCompatibilityProfileCatalog.TryGetForProcess(pid,
                out HookCompatibilityProfile catalog, _compatibilityProfiles);
            _learnedStore.TryGet(processName, current.Signature,
                out HookLearnedProfileEntry learned);
            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Replan(current,
                catalog, learned, _hookBuildHash.Value, _autoCompatibility, applied);
            if (plan.IsEmpty) return;

            var rearmed = new HookCompatibilityProbeSession(pid, plan, session.HasRenderedD3D12);
            IReadOnlyList<HookProbeAction> actions;
            int rearmCount;
            lock (_stateGate)
            {
                // The scan ran unlocked; only replace the session it was taken for.
                if (pid != _currentPid || !ReferenceEquals(_probeSession, session)) return;
                _probeSession = rearmed;
                _probeEvidenceSignature = current.Signature;
                _probeStandDownSinceTickMs = 0;
                _evidenceRescanIntervalMs = 0;
                rearmCount = ++_probeRearmCount;
                // The hook is already injected; the session needs that to start observing. The
                // fallback of the old session goes with it: it hides the hook, and a hidden hook
                // only yields inconclusive samples, so the new stage was never judged and the
                // overlay stayed off (The Last Caretaker, 2026-12-12). A stage that fails again
                // sets it again.
                var rearmActions = new List<HookProbeAction>(rearmed.OnInjectionSucceeded(nowTickMs))
                {
                    new HookProbeAction(HookProbeActionKind.SetFallback)
                };
                actions = rearmActions;
            }

            Log.Information(
                "HookOverlay: compatibility evidence for pid {pid} ('{process}') changed from {previous} to {signature} " +
                "while the in-game overlay was standing down — re-probing [{evidence}] from stage {index}/{stages} {stage} " +
                "(re-plan {rearm}/{maxRearms}); {reason}",
                pid, processName, knownSignature ?? "unknown", current.Signature,
                current.Describe(), plan.StartIndex + 1, plan.Ladder.Count,
                plan.StartStage?.DisplayName ?? "none", rearmCount, MaxProbeRearmsPerProcess,
                plan.Reason);

            ExecuteProbeActions(pid, rearmed, actions);
            if (!TryPublishStage(pid, plan.StartStage, out string publishError))
            {
                Log.Warning(
                    "HookOverlay: could not publish the re-planned compatibility stage for pid {pid} — {error}",
                    pid, publishError);
            }
        }

        // Kept separate from process/module scans so FG-switch tests exercise the manager's
        // actual settlement gate without injecting a hook or loading vendor DLLs.
        /// <summary>
        /// The wait after an evidence scan of a standing-down target that found no change:
        /// <see cref="ProbeEvidenceRescanIntervalMs"/>, doubled after every scan up to
        /// <see cref="MaxEvidenceRescanIntervalMs"/>. 0 starts a stand-down.
        /// </summary>
        internal static ulong NextEvidenceRescanIntervalMs(ulong previousMs)
            => previousMs == 0 ? ProbeEvidenceRescanIntervalMs
                : Math.Min(previousMs * 2, MaxEvidenceRescanIntervalMs);

        internal static bool CanRearmProbeForChangedEvidence(HookProbeSettlement settlement)
            => settlement == HookProbeSettlement.Learned || settlement == HookProbeSettlement.GaveUp ||
               settlement == HookProbeSettlement.RestartPending;

        private bool RefreshVulkanInjectionGate(int pid, bool forceProbe = false)
        {
            long now = Stopwatch.GetTimestamp();
            bool firstEvaluation;
            lock (_gate)
            {
                firstEvaluation = !_nextVulkanProbe.ContainsKey(pid);
                if (!forceProbe &&
                    _nextVulkanProbe.TryGetValue(pid, out long retryAt) && now < retryAt)
                    return !_vulkanBlocks.ContainsKey(pid);
            }

            bool probeOk = VulkanActivityProbe.TryHasRecentPresent(
                pid, out bool recent, out bool hasEverPresented,
                out bool yieldedToDxgi, out string probeError);

            // A recent Vulkan present is the strongest signal, but the renderer-state mapping it
            // is read from only exists once the layer has presented — PresentMon reports a Vulkan
            // swapchain as DXGI well before that, so relying on it alone races the very first
            // frames and injects the DXGI hook into a Vulkan title. The loaded layer module
            // closes that startup window because the Vulkan loader maps it during
            // vkCreateInstance. It is not permanent proof of presentation: some DXGI titles
            // initialize Vulkan only for an auxiliary API and never create a Vulkan swapchain.
            // A layer that has permanently yielded (PreferDxgi) is exempt — that is the
            // documented fail-open path where DXGI is supposed to take over.
            string layerError = null;
            VulkanLayerPresence layerPresence = probeOk && !recent && !yieldedToDxgi
                ? VulkanLayerModuleProbe.GetPresence(pid, out layerError, forceRescan: forceProbe)
                : VulkanLayerPresence.Absent;
            bool layerLoaded = layerPresence == VulkanLayerPresence.Loaded;
            // An unreadable module list is not evidence of absence. Injection is irreversible
            // and a wrong "no Vulkan" costs the overlay entirely, while waiting costs one more
            // probe interval — so an inconclusive scan holds the hook back.
            bool layerUnknown = layerPresence == VulkanLayerPresence.Unknown;

            bool firstPresentGraceElapsed = false;
            if (probeOk && layerLoaded && !hasEverPresented && !yieldedToDxgi)
            {
                long awaitingSince;
                lock (_gate)
                {
                    if (!_vulkanLayerAwaitingFirstPresentSince.TryGetValue(pid,
                        out awaitingSince))
                    {
                        awaitingSince = now;
                        _vulkanLayerAwaitingFirstPresentSince[pid] = awaitingSince;
                    }
                }
                firstPresentGraceElapsed = HasVulkanLayerFirstPresentGraceElapsed(
                    awaitingSince, now);
            }
            else if (probeOk &&
                (hasEverPresented || yieldedToDxgi || layerPresence == VulkanLayerPresence.Absent))
            {
                lock (_gate) _vulkanLayerAwaitingFirstPresentSince.Remove(pid);
            }

            bool allowed = IsDxgiInjectionAllowed(probeOk, recent, layerLoaded,
                layerUnknown, hasEverPresented, firstPresentGraceElapsed);
            string reason = !probeOk
                ? $"Vulkan activity probe failed ({probeError ?? "unknown error"})"
                : recent
                    ? "recent Vulkan presents"
                    : layerLoaded
                        ? hasEverPresented
                            ? "the CapFrameX Vulkan layer has presented in this process"
                            : !firstPresentGraceElapsed
                                ? "the CapFrameX Vulkan layer is waiting for its first present"
                                : null
                        : layerUnknown
                            ? $"Vulkan layer check inconclusive ({layerError ?? "unknown error"})"
                            : null;

            if (firstEvaluation)
            {
                // The decision to permit injection is irreversible and was previously invisible:
                // only blocks were logged, so a wrong "allow" left no trace at all. Report the
                // module scan as skipped rather than as "Absent" when a stronger signal already
                // settled the decision — otherwise the line reads like a missing layer.
                bool layerChecked = probeOk && !recent && !yieldedToDxgi;
                Log.Information(
                    "HookOverlay: Vulkan gate for pid {pid} ('{process}') — probeOk {probeOk}, " +
                    "recentPresent {recent}, yieldedToDxgi {yielded}, layer {layer}; " +
                    "DXGI injection {decision}",
                    pid, _currentProcessName ?? "unknown", probeOk, recent, yieldedToDxgi,
                    layerChecked ? layerPresence.ToString() : "not checked",
                    allowed ? "allowed" : "suppressed");
            }

            lock (_gate)
            {
                // Cache both outcomes briefly. A missing map is the normal DXGI case and frame
                // rows can arrive many times per second. The forceProbe immediately before
                // LoadLibrary still bypasses this cache and closes the Vulkan activation race.
                _nextVulkanProbe[pid] = now + VulkanProbeRetryTicks;
                if (!allowed)
                {
                    bool changed = !_vulkanBlocks.TryGetValue(pid, out string previousReason) ||
                        !string.Equals(previousReason, reason, StringComparison.Ordinal);
                    _vulkanBlocks[pid] = reason;
                    if (changed)
                    {
                        Log.Information(
                            "HookOverlay: DXGI injection into pid {pid} ('{process}') suppressed ({reason})",
                            pid, _currentProcessName ?? "unknown", reason);
                    }
                }
                else
                {
                    if (_vulkanBlocks.Remove(pid))
                    {
                        if (layerLoaded && !hasEverPresented && firstPresentGraceElapsed)
                        {
                            Log.Information(
                                "HookOverlay: Vulkan layer in pid {pid} ('{process}') produced no presents " +
                                "during the {graceSeconds:0.#} s startup grace; DXGI injection allowed",
                                pid, _currentProcessName ?? "unknown",
                                VulkanLayerFirstPresentGraceMs / 1000d);
                        }
                        else
                        {
                            Log.Information(
                                "HookOverlay: Vulkan no longer renders pid {pid}; DXGI injection allowed",
                                pid);
                        }
                    }
                }
            }

            bool reasonChanged = false;
            lock (_stateGate)
            {
                if (pid == _currentPid && !string.Equals(_vulkanBlockReason, reason,
                    StringComparison.Ordinal))
                {
                    _vulkanBlockReason = reason;
                    reasonChanged = true;
                }
            }
            if (reasonChanged) PublishStatus();

            return allowed;
        }

        internal static bool IsDxgiInjectionAllowed(bool probeSucceeded,
            bool hasRecentVulkanPresent, bool vulkanLayerLoaded,
            bool vulkanLayerCheckInconclusive = false,
            bool vulkanLayerHasEverPresented = false,
            bool vulkanLayerFirstPresentGraceElapsed = false)
            => probeSucceeded && !hasRecentVulkanPresent &&
               (!vulkanLayerLoaded ||
                (!vulkanLayerHasEverPresented && vulkanLayerFirstPresentGraceElapsed)) &&
               !vulkanLayerCheckInconclusive;

        internal static bool HasVulkanLayerFirstPresentGraceElapsed(long awaitingSince,
            long now)
            => now >= awaitingSince &&
               now - awaitingSince >= VulkanLayerFirstPresentGraceTicks;

        /// <summary>
        /// Refuses injection into a process that was ALREADY RUNNING when the in-game hook was
        /// switched on AND already carries another overlay's present hook.
        /// </summary>
        /// <remarks>
        /// Injecting into a live D3D12 device that other overlays are drawing into crashed
        /// LEGO Batman (UE 5.6, AMD) with a GPU device removal one second after the first publish,
        /// while the identical switch had succeeded 25 minutes earlier — it is a race, not a fixed
        /// incompatibility. Neither condition alone is a usable signal: RTSS is loaded in every
        /// game while it runs and the Steam overlay in every Steam title, so blocking on the
        /// modules alone would disable the in-game hook nearly everywhere; and a mid-session
        /// injection without foreign hooks has not been observed to fail. Requiring BOTH keeps the
        /// normal case (game started with the hook already enabled) completely untouched.
        /// </remarks>
        private bool RefreshForeignOverlayGate(int pid)
        {
            lock (_gate)
            {
                if (_foreignOverlayBlocks.TryGetValue(pid, out string cached))
                    return cached == null;
            }

            bool startTimeKnown = TryIsMidSessionTarget(pid, out bool midSession);
            string[] modules = Array.Empty<string>();
            bool moduleScanOk = false;
            if (startTimeKnown && midSession)
                moduleScanOk = HookTargetPolicy.TryGetForeignOverlayModules(pid, out modules, out _);

            string reason = IsForeignOverlayInjectionBlocked(startTimeKnown, midSession,
                moduleScanOk, modules.Length)
                ? $"the game was already running when the in-game overlay was enabled and " +
                  $"another overlay is hooked into it ({string.Join(", ", modules)}); " +
                  $"restart the game to use the in-game overlay"
                : null;

            bool firstEvaluation;
            lock (_gate)
            {
                firstEvaluation = !_foreignOverlayBlocks.ContainsKey(pid);
                _foreignOverlayBlocks[pid] = reason;
            }

            if (firstEvaluation)
            {
                if (reason != null)
                    Log.Warning("HookOverlay: injection into pid {pid} ('{process}') blocked — {reason}",
                        pid, _currentProcessName ?? "unknown", reason);
                else
                    Log.Information("HookOverlay: foreign-overlay gate for pid {pid} ('{process}') — passed",
                        pid, _currentProcessName ?? "unknown");
            }

            bool reasonChanged = false;
            lock (_stateGate)
            {
                if (pid == _currentPid &&
                    !string.Equals(_foreignOverlayBlockReason, reason, StringComparison.Ordinal))
                {
                    _foreignOverlayBlockReason = reason;
                    reasonChanged = true;
                }
            }
            if (reasonChanged) PublishStatus();

            return reason == null;
        }

        /// <summary>
        /// The gate's decision, isolated from process and module lookups so it can be tested.
        /// EVERY condition must hold — each unknown falls open, because a wrongly withheld
        /// injection costs the overlay outright while the crash it guards against is a race that
        /// needs the mid-session + foreign-hook combination to occur at all.
        /// </summary>
        internal static bool IsForeignOverlayInjectionBlocked(bool startTimeKnown, bool midSession,
            bool moduleScanOk, int foreignModuleCount)
            => startTimeKnown && midSession && moduleScanOk && foreignModuleCount > 0;

        /// <summary>
        /// Whether injecting into a process started at <paramref name="processStartUtc"/> would be a
        /// MID-SESSION injection. Only a runtime switch counts: while <paramref name="hookEnabledAtUtc"/>
        /// is <see cref="DateTime.MinValue"/> the hook came from the stored configuration at startup,
        /// and a game that was already open then is the normal case — not a renderer switch.
        /// </summary>
        internal static bool IsMidSession(DateTime processStartUtc, DateTime hookEnabledAtUtc)
            => hookEnabledAtUtc != DateTime.MinValue && processStartUtc < hookEnabledAtUtc;

        /// <summary>
        /// True when <paramref name="pid"/> already existed when the hook overlay was enabled.
        /// Returns false when the start time is unreadable — an unknown age must not cost the
        /// overlay, so the gate falls open and behaves exactly as before.
        /// </summary>
        private bool TryIsMidSessionTarget(int pid, out bool midSession)
        {
            midSession = false;
            try
            {
                using (var process = Process.GetProcessById(pid))
                {
                    midSession = IsMidSession(process.StartTime.ToUniversalTime(), _hookEnabledAtUtc);
                    return true;
                }
            }
            catch (Exception ex) when (ex is ArgumentException ||
                                       ex is InvalidOperationException ||
                                       ex is System.ComponentModel.Win32Exception ||
                                       ex is NotSupportedException)
            {
                Log.Debug("HookOverlay: could not read the start time of pid {pid} ({message})",
                    pid, ex.Message);
                return false;
            }
        }

        // Without evaluateNow the call never scans the game (the row thread calls it): without a
        // verdict yet it returns false and changes nothing, and OnTargetVerdictChanged applies the
        // verdict once the background evaluation has one.
        private bool RefreshTargetPolicy(int pid, bool evaluateNow = false)
        {
            string reason = null;
            bool allowed = false;
            if (pid == _currentPid)
            {
                if (evaluateNow)
                    allowed = HookTargetPolicy.IsAllowedFresh(pid, out reason);
                else if (!HookTargetPolicy.TryGetVerdict(pid, out allowed, out reason))
                    return false;
            }
            bool visibilityChanged = allowed != _targetAllowed;
            _targetAllowed = allowed;
            bool reasonChanged;
            lock (_stateGate)
            {
                string currentReason = allowed ? null : reason;
                reasonChanged = !string.Equals(_targetBlockReason, currentReason,
                    StringComparison.Ordinal);
                _targetBlockReason = currentReason;
            }

            lock (_gate)
            {
                if (!allowed)
                {
                    if (!_policyBlocks.TryGetValue(pid, out string previousReason) ||
                        !string.Equals(previousReason, reason, StringComparison.Ordinal))
                    {
                        _policyBlocks[pid] = reason;
                        Log.Warning("HookOverlay: target PID {pid} blocked by target policy ({reason})",
                            pid, reason ?? "unknown reason");
                    }
                }
                else if (_policyBlocks.Remove(pid))
                {
                    Log.Information("HookOverlay: target PID {pid} now passes the target policy", pid);
                }
            }

            if (visibilityChanged) UpdateHookVisibility();
            if (visibilityChanged || reasonChanged) UpdateInGameAvailability();
            if (reasonChanged) PublishStatus();
            return allowed;
        }

        // A background evaluation of the target policy has a new verdict (thread pool). Apply it
        // as the rows would, and inject now that the target passes: a paused game delivers no
        // row that would.
        private void OnTargetVerdictChanged(int pid)
        {
            if (_disposed || pid <= 0 || pid != _currentPid) return;
            try
            {
                if (RefreshTargetPolicy(pid) && _enabled && IsDxgiRuntime(_currentRuntime))
                    TryInjectAsync(pid);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "HookOverlay: applying the target policy verdict of pid {pid} failed", pid);
            }
        }

        private void PublishStatus()
        {
            if (_disposed) return;
            try
            {
                int pid;
                int injectionPid;
                string runtime;
                string injectionError;
                string inGameUnavailableReason;
                string targetBlockReason;
                string vulkanBlockReason;
                string foreignOverlayBlockReason;
                string injectionDelayProfile;
                bool targetAllowed;
                bool injectionInProgress;
                bool injectionSucceeded;
                bool inGameUnavailable;
                ulong injectionDelayUntilTickMs;
                lock (_stateGate)
                {
                    pid = _currentPid;
                    runtime = _currentRuntime;
                    targetAllowed = _targetAllowed;
                    injectionPid = _injectionStatusPid;
                    injectionInProgress = _injectionInProgress;
                    injectionSucceeded = _injectionSucceeded;
                    inGameUnavailable = _inGameUnavailable;
                    inGameUnavailableReason = _inGameUnavailableReason;
                    injectionError = _lastInjectionError;
                    targetBlockReason = _targetBlockReason;
                    vulkanBlockReason = _vulkanBlockReason;
                    foreignOverlayBlockReason = _foreignOverlayBlockReason;
                    injectionDelayUntilTickMs = _injectionDelayUntilTickMs;
                    injectionDelayProfile = _injectionDelayProfile;
                }

                HookOverlayStatus status;
                if (!_enabled)
                {
                    status = new HookOverlayStatus(EHookOverlayStatus.Disabled,
                        detail: "The in-game hook overlay is disabled.");
                }
                else if (pid <= 0)
                {
                    status = new HookOverlayStatus(EHookOverlayStatus.Waiting,
                        detail: "Waiting for a game process.");
                }
                else if (string.IsNullOrWhiteSpace(runtime))
                {
                    status = new HookOverlayStatus(EHookOverlayStatus.Waiting, pid,
                        detail: $"PID {pid}: waiting for the presentation runtime.");
                }
                else
                {
                    bool hasDxgiStatus = HookStatusProbe.TryRead(pid,
                        out NativeHookStatusSnapshot native, out string dxgiProbeError);
                    // Timestamp after the read: a draw completed during the read is not in the future.
                    ulong nowTickMs = HookStatusProbe.CurrentTickCount;
                    HookOverlayStatus nativeStatus = hasDxgiStatus
                        ? HookOverlayStatusEvaluator.EvaluateNative(pid, runtime, native,
                            nowTickMs)
                        : null;
                    UpdateNativeStatusFallback(pid, hasDxgiStatus, native, nativeStatus?.State,
                        nowTickMs);
                    // Before the status text is assembled, so a re-plan shows up as "Probing"
                    // in the very pass that starts it.
                    TryRearmProbeOnEvidenceChange(pid, nativeStatus?.State, nowTickMs);
                    HookCompatibilityProbeSession session;
                    lock (_stateGate)
                    {
                        inGameUnavailable = _inGameUnavailable;
                        inGameUnavailableReason = _inGameUnavailableReason;
                        session = _probeSession != null && _probeSession.ProcessId == pid
                            ? _probeSession
                            : null;
                    }
                    if (nativeStatus != null && session != null)
                    {
                        HookCompatibilityStage stage = session.CurrentStage;
                        nativeStatus = HookOverlayStatusEvaluator.WithProbe(nativeStatus,
                            new HookProbeStatusView(session.Observing && session.ProbingEnabled,
                                session.StageNumber, session.StageCount,
                                stage?.DisplayName ?? "none",
                                session.RemainingBudgetMs(nowTickMs)));
                    }
                    bool vulkanProbeOk = VulkanActivityProbe.TryRead(pid,
                        out VulkanActivitySnapshot vulkan, out string vulkanProbeError);
                    bool hasVulkanStatus = vulkanProbeOk && vulkan.IsLayerLoaded &&
                        vulkan.LastVulkanPresentTickMs > 0;
                    long vulkanHeartbeatAge = hasVulkanStatus
                        ? HookStatusProbe.GetHeartbeatAgeMilliseconds(
                            vulkan.LastVulkanPresentTickMs, nowTickMs)
                        : -1;
                    bool dxgiTransitionStarted = injectionPid == pid &&
                        (injectionInProgress || injectionSucceeded ||
                         !string.IsNullOrEmpty(injectionError));
                    bool useVulkanStatus = ShouldUseVulkanStatus(runtime, hasVulkanStatus,
                        vulkanHeartbeatAge, hasDxgiStatus, dxgiTransitionStarted);

                    HookOverlayStatus vulkanLearningStatus = null;
                    if (useVulkanStatus && targetAllowed)
                    {
                        vulkanLearningStatus = PollVulkanLearning(pid, vulkan, nowTickMs);
                    }
                    else
                    {
                        ResetVulkanLearning();
                    }
                    UpdateInGameAvailability();
                    bool hookFreeFallback;
                    lock (_stateGate)
                    {
                        inGameUnavailable = _inGameUnavailable;
                        inGameUnavailableReason = _inGameUnavailableReason;
                        hookFreeFallback = _hookFreeFallbackActive;
                    }

                    if (inGameUnavailable && hookFreeFallback)
                    {
                        status = CreateHookFreeFallbackStatus(pid, runtime,
                            _appConfiguration.IsOverlayActive, inGameUnavailableReason);
                    }
                    else if (inGameUnavailable)
                    {
                        bool visible = _appConfiguration.IsOverlayActive;
                        status = CreateInGameUnavailableStatus(pid, runtime, visible,
                            inGameUnavailableReason);
                        // Nothing draws this session, but the state the user should act
                        // on is "restart the game": the next launch starts on the next stage.
                        if (visible && session != null && session.RestartPending)
                            status = new HookOverlayStatus(EHookOverlayStatus.RestartPending,
                                pid, runtime, status.Detail);
                    }
                    else if (useVulkanStatus)
                    {
                        if (!targetAllowed)
                        {
                            string reason = string.IsNullOrEmpty(targetBlockReason)
                                ? "checking the target policy" : targetBlockReason;
                            status = new HookOverlayStatus(EHookOverlayStatus.Waiting, pid,
                                "Vulkan", $"PID {pid}, Vulkan: {reason}.");
                        }
                        else if (!vulkanProbeOk)
                        {
                            status = new HookOverlayStatus(EHookOverlayStatus.Error, pid,
                                "Vulkan", $"PID {pid}, Vulkan: layer status unavailable " +
                                $"({vulkanProbeError}).");
                        }
                        else
                        {
                            status = vulkanLearningStatus ?? HookOverlayStatusEvaluator.EvaluateVulkan(pid, "Vulkan",
                                vulkan, nowTickMs, _appConfiguration.IsOverlayActive);
                        }
                    }
                    else if (!IsDxgiRuntime(runtime))
                    {
                        status = new HookOverlayStatus(EHookOverlayStatus.Waiting, pid, runtime,
                            $"PID {pid}, {runtime}: unsupported presentation runtime.");
                    }
                    // Ahead of the Vulkan suppression on purpose: that one resolves by itself once
                    // the probe settles, this one never does without a game restart.
                    else if (!string.IsNullOrEmpty(foreignOverlayBlockReason))
                    {
                        status = new HookOverlayStatus(EHookOverlayStatus.Blocked, pid, runtime,
                            $"PID {pid}, {runtime}: injection blocked — {foreignOverlayBlockReason}.");
                    }
                    else if (!string.IsNullOrEmpty(vulkanBlockReason))
                    {
                        status = new HookOverlayStatus(EHookOverlayStatus.Waiting, pid, runtime,
                            $"PID {pid}, {runtime}: DXGI injection suppressed ({vulkanBlockReason}).");
                    }
                    else if (!targetAllowed)
                    {
                        string reason = string.IsNullOrEmpty(targetBlockReason)
                            ? "checking the target policy" : targetBlockReason;
                        status = new HookOverlayStatus(EHookOverlayStatus.Waiting, pid, runtime,
                            $"PID {pid}, {runtime}: {reason}.");
                    }
                    else if (hasDxgiStatus)
                    {
                        status = nativeStatus;
                    }
                    else if (injectionPid == pid && injectionInProgress &&
                        injectionDelayUntilTickMs > nowTickMs)
                    {
                        ulong remainingMs = injectionDelayUntilTickMs - nowTickMs;
                        double remainingSeconds = Math.Ceiling(remainingMs / 1000.0);
                        status = new HookOverlayStatus(EHookOverlayStatus.Waiting, pid, runtime,
                            $"PID {pid}, {runtime}: compatibility profile " +
                            $"{injectionDelayProfile} delays injection for " +
                            $"{remainingSeconds:0} more seconds.");
                    }
                    else if (injectionPid == pid && injectionInProgress)
                    {
                        status = new HookOverlayStatus(EHookOverlayStatus.Injecting, pid, runtime,
                            $"PID {pid}, {runtime}: injecting the in-game hook.");
                    }
                    else if (injectionPid == pid && !string.IsNullOrEmpty(injectionError))
                    {
                        status = new HookOverlayStatus(EHookOverlayStatus.Error, pid, runtime,
                            $"PID {pid}, {runtime}: {injectionError}");
                    }
                    else if (injectionPid == pid && injectionSucceeded)
                    {
                        string detail = string.IsNullOrEmpty(dxgiProbeError)
                            ? $"PID {pid}, {runtime}: hook injected; waiting for native status and the first Present."
                            : $"PID {pid}, {runtime}: hook injected; native status unavailable ({dxgiProbeError}).";
                        status = new HookOverlayStatus(EHookOverlayStatus.Injected, pid, runtime,
                            detail);
                    }
                    else
                    {
                        status = new HookOverlayStatus(EHookOverlayStatus.Waiting, pid, runtime,
                            $"PID {pid}, {runtime}: waiting to inject the hook.");
                    }
                }

                _statusService.Publish(status);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "HookOverlay: failed to refresh the hook status");
            }
        }

        // Copy the source DLL to LocalAppData\CapFrameX\hook\cfx_osd_hook_<hash8>.dll and
        // return that path. The copy is what games load and lock, keeping the app-bin DLL
        // free so CapFrameX can be rebuilt/updated while injected games are running.
        // First eight hex digits of the DLL's SHA-256: the tag of the injectable copy and the
        // build identity a learned compatibility profile is bound to. Null when unreadable.
        internal static string ComputeHookTag(string dllPath)
        {
            try
            {
                if (string.IsNullOrEmpty(dllPath) || !File.Exists(dllPath)) return null;
                using (var sha = SHA256.Create())
                using (var fs = File.OpenRead(dllPath))
                    return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "")
                        .Substring(0, 8).ToLowerInvariant();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private string PrepareInjectableCopy(string sourceDll, string arch)
        {
            try
            {
                string tag = ComputeHookTag(sourceDll);
                if (tag == null) return null;

                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CapFrameX", "hook", arch);
                Directory.CreateDirectory(dir);
                var target = Path.Combine(dir, $"cfx_osd_hook_{tag}.dll");

                if (!File.Exists(target))
                {
                    try { File.Copy(sourceDll, target, overwrite: false); }
                    catch (IOException) { /* created concurrently, or same-content file already present */ }
                }
                TryCleanupOldCopies(dir, target);
                return File.Exists(target) ? target : null;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "HookOverlay: PrepareInjectableCopy failed");
                return null;
            }
        }

        // Best-effort removal of stale copies from earlier versions. Files a running game
        // still holds are locked and simply left in place.
        private static void TryCleanupOldCopies(string dir, string keep)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir, "cfx_osd_hook_*.dll"))
                {
                    if (string.Equals(f, keep, StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(f); } catch { /* locked by a running game */ }
                }
            }
            catch { }
        }

        private void PruneExited()
        {
            lock (_gate)
            {
                _injected.RemoveWhere(p => !IsProcessAlive(p));
                _successfulInjections.RemoveWhere(p => !IsProcessAlive(p));
                _injectionRetryBackoff.Prune(IsProcessAlive);
                _compatibilityDelay.Prune(IsProcessAlive);
                VulkanLayerModuleProbe.Prune(IsProcessAlive);
                var stalePolicyPids = new List<int>();
                foreach (int pid in _policyBlocks.Keys)
                    if (!IsProcessAlive(pid)) stalePolicyPids.Add(pid);
                foreach (int pid in stalePolicyPids)
                    _policyBlocks.Remove(pid);
                var staleVulkanPids = new List<int>();
                foreach (int pid in _vulkanBlocks.Keys)
                    if (!IsProcessAlive(pid)) staleVulkanPids.Add(pid);
                foreach (int pid in staleVulkanPids)
                    _vulkanBlocks.Remove(pid);
                var staleVulkanProbePids = new List<int>();
                foreach (int pid in _nextVulkanProbe.Keys)
                    if (!IsProcessAlive(pid)) staleVulkanProbePids.Add(pid);
                foreach (int pid in staleVulkanProbePids)
                    _nextVulkanProbe.Remove(pid);
                var staleVulkanFirstPresentPids = new List<int>();
                foreach (int pid in _vulkanLayerAwaitingFirstPresentSince.Keys)
                    if (!IsProcessAlive(pid)) staleVulkanFirstPresentPids.Add(pid);
                foreach (int pid in staleVulkanFirstPresentPids)
                    _vulkanLayerAwaitingFirstPresentSince.Remove(pid);
                var staleCompatibilityPids = new List<int>();
                foreach (int pid in _compatibilityChannels.Keys)
                    if (!IsProcessAlive(pid)) staleCompatibilityPids.Add(pid);
                foreach (int pid in staleCompatibilityPids)
                    DisposeCompatibilityChannelLocked(pid);
            }
        }

        // Every diagnostic here is keyed by PID alone, which cannot answer the first question an
        // unexpected hook target raises: which process is this? Resolved once per selection.
        private static string ResolveProcessName(int pid)
        {
            if (pid <= 0) return "none";
            try
            {
                using (var process = Process.GetProcessById(pid))
                    return process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException ||
                                       ex is InvalidOperationException ||
                                       ex is System.ComponentModel.Win32Exception ||
                                       ex is NotSupportedException)
            {
                return "unknown";
            }
        }

        private static bool IsProcessAlive(int pid)
        {
            try
            {
                using (var p = Process.GetProcessById(pid))
                    return !p.HasExited;
            }
            catch (ArgumentException) { return false; } // no such process
            catch (InvalidOperationException) { return false; }
            // A query failure is not proof that the target exited. Keep reporting the in-game
            // overlay as unavailable unless Windows conclusively reports that the PID is gone.
            catch (System.ComponentModel.Win32Exception) { return true; }
            catch (NotSupportedException) { return true; }
        }

        private sealed class EarlyInjectionTarget
        {
            internal EarlyInjectionTarget(string processName, string executablePath,
                string requiredModuleName)
            {
                ProcessName = processName;
                ExecutablePath = executablePath;
                RequiredModuleName = requiredModuleName;
                RequiredModuleNames = new[] { requiredModuleName };
                WatchedSinceUtc = DateTime.UtcNow;
            }

            internal string ProcessName { get; }
            internal string ExecutablePath { get; }
            internal string RequiredModuleName { get; }
            internal string[] RequiredModuleNames { get; }
            /// <summary>Since when CapFrameX can see this target start (see <see cref="ResolveEarlyPathAttachMode"/>).</summary>
            internal DateTime WatchedSinceUtc { get; }
        }

        /// <summary>
        /// The attach an injection through the early path really is. The path watches process
        /// starts, but its probe also finds a target that already ran when CapFrameX started
        /// watching for it (CapFrameX started next to the game, or the in-game renderer was
        /// switched on): such a game may long have created its swapchain and queues, so the
        /// injection is a late attach and its stage is planned and judged as one. An unreadable
        /// start time counts as late too: a late attach wrongly called early can exhaust an early
        /// stage that never ran, the other mistake only defers early injection by one launch.
        /// </summary>
        internal static HookAttachMode ResolveEarlyPathAttachMode(DateTime? processStartUtc,
            DateTime targetWatchedSinceUtc, DateTime hookEnabledAtUtc)
        {
            if (!processStartUtc.HasValue) return HookAttachMode.Late;
            DateTime watchedSince = hookEnabledAtUtc > targetWatchedSinceUtc
                ? hookEnabledAtUtc
                : targetWatchedSinceUtc;
            return processStartUtc.Value >= watchedSince ? HookAttachMode.Early : HookAttachMode.Late;
        }

        /// <summary>
        /// A planned session waits on the shelf unless its process is the overlay target, also
        /// while no process is selected: only the target is observed, and a session taken from
        /// the shelf resumes without charging the time it was not observed.
        /// </summary>
        internal static bool WaitsForSelection(int processId, int selectedProcessId)
            => processId != selectedProcessId;

        /// <summary>
        /// The learned entry an early injection ran for when neither signature finds one: the
        /// newest entry of the executable whose start stage registered an early target (see
        /// AddConfiguredEarlyInjectionTargets). Which runtimes are resident when the gate module
        /// maps varies between launches (Metro 2033 Redux: DLSS-G or not), so the thin signature
        /// can miss the entry. Planned from scratch, the session then described no early
        /// injection, and its verified outcome overwrote the entry's early stage.
        /// </summary>
        internal static HookLearnedProfileEntry SelectEarlyInjectionEntry(
            IReadOnlyList<HookLearnedProfileEntry> newestFirst, string hookBuildHash)
        {
            if (newestFirst == null) return null;
            foreach (HookLearnedProfileEntry entry in newestFirst)
            {
                HookCompatibilityStage stage = HookCompatibilityStagePlanner.LearnedStartStage(
                    entry, hookBuildHash);
                if (stage != null && stage.RequiresEarlyInjection) return entry;
            }
            return null;
        }

        private static DateTime? TryReadProcessStartUtc(int pid)
        {
            try
            {
                using (var process = Process.GetProcessById(pid))
                    return process.StartTime.ToUniversalTime();
            }
            catch (Exception ex) when (ex is ArgumentException ||
                                       ex is InvalidOperationException ||
                                       ex is System.ComponentModel.Win32Exception ||
                                       ex is NotSupportedException)
            {
                return null;
            }
        }

        // Resolve a staged hook DLL relative to the app-output 'hook' folder: the x64 DLL
        // ("cfx_osd_hook.dll") or the x86 DLL ("x86\cfx_osd_hook.dll"). The build stages these into
        // 'hook' (not next to the exe) so a game locking the injected COPY never touches the app
        // tree. envVar gives a dev/testing override.
        private static string ResolveHookAsset(string relative, string envVar)
        {
            var envOverride = Environment.GetEnvironmentVariable(envVar);
            if (!string.IsNullOrEmpty(envOverride) && File.Exists(envOverride)) return envOverride;

            foreach (var dir in new[]
            {
                AppDomain.CurrentDomain.BaseDirectory,
                Path.GetDirectoryName(typeof(HookOverlayManager).Assembly.Location),
            })
            {
                if (string.IsNullOrEmpty(dir)) continue;
                var candidate = Path.Combine(dir, "hook", relative);
                if (File.Exists(candidate)) return candidate;
            }
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory ?? string.Empty, "hook", relative);
        }

        public void Dispose()
        {
            lock (_availabilityGate)
            {
                if (_disposed) return;
                _disposed = true;
            }
            HookTargetPolicy.VerdictChanged -= OnTargetVerdictChanged;
            _statusTimer?.Dispose();
            _earlyInjectionTimer?.Dispose();
            StopProcessStartWatcher();
            _pidSub?.Dispose();
            _enabledSub?.Dispose();
            _visibilitySub?.Dispose();
            _showSub?.Dispose();
            _runtimeSub?.Dispose();
            _profileReports?.End(_currentPid, "host-stopped");
            _learnedStoreSub?.Dispose();
            _visibility?.Dispose();
            ResetVulkanLearning();
            lock (_gate)
            {
                foreach (HookCompatibilityChannel channel in _compatibilityChannels.Values)
                    channel.Dispose();
                _compatibilityChannels.Clear();
            }
            _statusService.Publish(new HookOverlayStatus(EHookOverlayStatus.Disabled,
                detail: "The in-game hook overlay is disabled."));
            // After _disposed is set, UpdateInGameAvailability no longer publishes.
            _hookFreeFallbackStream.Dispose();
            // The injected hook disables itself when it observes CapFrameX exiting (it polls
            // a SYNCHRONIZE handle to this process), so no explicit teardown signal is needed.
        }
    }
}
