using CapFrameX.Capture.Contracts;
using CapFrameX.Configuration;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Extensions;
using CapFrameX.Hotkey;
using CapFrameX.PMD.Benchlab;
using CapFrameX.PMD.Powenetics;
using CapFrameX.PresentMonInterface;
using CapFrameX.Remote;
using CapFrameX.Updater;
using CapFrameX.ViewModel;
using DryIoc;
using Newtonsoft.Json;
using Prism.DryIoc;
using Prism.Events;
using Serilog;
using System;
using System.Configuration;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reactive.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Windows;
using System.Windows.Threading;

namespace CapFrameX
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : PrismApplication
    {
        private EmbeddedWebServerHost _webServer;
        private bool _isSingleInstance = true;
        // Set when the app exits before Prism initialization, so the shutdown sequence below has
        // nothing to tear down.
        private bool _skipShutdownSequence;
        // Set when startup is aborted (e.g. missing admin rights), so Prism and the splash flow
        // are skipped.
        private bool _startupAborted;
        private const string ActivationName = "CapFrameX.ShowMainWindow";

        private Mutex _mutex;
        private InstanceActivation _instanceActivation;
        // Exists while this session runs. A start that finds the marker of an earlier session
        // reports how that one ended, see BeginSessionMarker.
        private SessionMarkerFile _sessionMarkerFile;
        private SessionMarker _sessionMarker;
        private static string _logDirectory;

        public App()
        {
            StartupPerformanceLogger.Start();
        }

        // Runs to completion synchronously: with the window reveal no longer waiting on hardware
        // detection there is nothing left to await, and an "async void" entry point would only
        // reintroduce the awkward exception path it is known for.
        protected override void OnStartup(StartupEventArgs e)
        {
            StartupPerformanceLogger.Mark("App.OnStartup entered (application resources loaded)");

            // After downloading an update the previous instance starts this one and exits. Waiting
            // for it comes before the single-instance mutex, which the previous instance releases
            // early in its shutdown; the staged package is then installed further down.
            string previousInstanceResult;
            using (StartupPerformanceLogger.Measure("Previous instance exit"))
            {
                previousInstanceResult = UpdateRestart.WaitForPreviousInstance(e.Args,
                    Environment.ProcessPath, UpdateRestart.ShutdownGracePeriod);
            }

            const string appName = "CapFrameX";
            bool createdNew;
            using (StartupPerformanceLogger.Measure("Single-instance mutex initialization"))
            {
                _mutex = new Mutex(true, appName, out createdNew);
            }

            if (!createdNew)
            {
                try
                {
                    if (!InstanceActivation.RequestFromRunningInstance(ActivationName))
                        MessageBox.Show(CxLang.T("AppHelper_ThereIsAlreadyAnInstance"));
                }
                catch (Exception ex)
                {
                    InitializeLogger();
                    StartupPerformanceLogger.LoggerReady();
                    Log.Logger.Fatal(ex, "The running CapFrameX could not be asked to show its window.");
                }

                _isSingleInstance = false;
                Current.Shutdown();
            }
            else
            {
                _instanceActivation = new InstanceActivation(ActivationName);
                Version outdatedVCRedistVersion = null;

                // We need to check for the .NET Desktop Runtime and C++ redistributables.
                using (StartupPerformanceLogger.Measure("Runtime dependency check"))
                {
                    try
                    {
                        var checkReport = AppDependencyChecker.CheckAndNotifyMissingDependencies();
                        outdatedVCRedistVersion = checkReport.OutdatedVCRedistVersion;

                        if (!checkReport.Valid)
                        {
                            var netRuntimeMessage = checkReport.MissingDotNetFrameworkVersion != null
                                ? $"- .NET Desktop Runtime {checkReport.MissingDotNetFrameworkVersion} is not installed.\n"
                                : string.Empty;

                            var vcRedistMessage = checkReport.MissingVCRedistVersions != null
                                ? $"- Visual C++ Redistributables missing: {string.Join(", ", checkReport.MissingVCRedistVersions)}\n"
                                : string.Empty;

                            // Show info message to user
                            MessageBox.Show($"CapFrameX requires certain dependencies to be installed on the system.\n\n" +
                                $"The following dependencies are missing:\n" +
                                $"{netRuntimeMessage}" +
                                $"{vcRedistMessage}" +
                                $"\nPlease install the missing dependencies and restart CapFrameX.",
                                "Missing Dependencies",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error);

                            // Missing dependencies, exit application
                            Current.Shutdown();
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        // Log error
                        Log.Logger.Fatal(ex, "Exception in AppDependencyChecker");
                    }
                }

                // Initialize portable mode detection before anything else
                using (StartupPerformanceLogger.Measure("Portable mode detection"))
                {
                    PortableModeDetector.Initialize();
                }

                if (PortableModeDetector.LoadError != null)
                {
                    UseStartupLanguage();
                    AbortStartup(CxLang.Format("Appxaml_PortableConfigInvalid01", PortableModeDetector.PortableConfigPath, PortableModeDetector.LoadError),
                        CxLang.T("Appxaml_PortableConfigInvalidTitle"));
                    return;
                }

                using (StartupPerformanceLogger.Measure("Logging initialization"))
                {
                    try
                    {
                        InitializeLogger();
                    }
                    catch (Exception ex)
                    {
                        UseStartupLanguage();
                        AbortStartup(CxLang.Format("Appxaml_LogFolderUnavailable01", PathService.GetLogsFolder(), ex.Message),
                            CxLang.T("Appxaml_LogFolderUnavailableTitle"));
                        return;
                    }
                }
                StartupPerformanceLogger.LoggerReady();

                if (previousInstanceResult != null)
                    Log.Logger.Information(previousInstanceResult);

                // Only a warning: CapFrameX starts on an older runtime, and setup updates it.
                if (outdatedVCRedistVersion != null)
                    Log.Logger.Warning("The installed Visual C++ Redistributable (x64) {Installed} is older than {Minimum}. " +
                        "Please update it: https://aka.ms/vc14/vc_redist.x64.exe",
                        outdatedVCRedistVersion, AppDependencyChecker.MinimumVCRedistVersion);

                // An autostart task registered by an older version starts CapFrameX below normal
                // priority, which PresentMon would inherit. Raised before anything is started.
                using (StartupPerformanceLogger.Measure("Process priority check"))
                {
                    try
                    {
                        var previousPriority = StartupProcessPriority.RaiseCurrentProcess();
                        if (previousPriority != null)
                            Log.Logger.Information("Started with process priority {previous}, raised to Normal.",
                                previousPriority.Value);
                    }
                    catch (Exception ex)
                    {
                        Log.Logger.Warning(ex, "Could not raise the process priority to Normal.");
                    }
                }

                // An update staged by a previous session is installed here, before anything else
                // is built: the installer replaces the files of the running app, so CapFrameX has
                // to be on its way out by the time it starts.
                using (StartupPerformanceLogger.Measure("Pending update installation"))
                {
                    var runningVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                    var installerStarted = UpdateInstaller.TryStartPendingUpdate(
                        PathService.GetUpdatesFolder(),
                        runningVersion,
                        message => Log.Logger.Information(message),
                        (exception, message) =>
                        {
                            if (exception == null)
                                Log.Logger.Error(message);
                            else
                                Log.Logger.Error(exception, message);
                        },
                        (version, question) => ConfirmPendingInstall(version, question, runningVersion));

                    if (installerStarted)
                    {
                        // Nothing has been started yet, so there is nothing to shut down either.
                        _skipShutdownSequence = true;
                        Current.Shutdown();
                        return;
                    }
                }

                // Before anything is written: an archive program that runs CapFrameX.exe from its
                // temporary folder deletes that folder while CapFrameX is still running.
                using (StartupPerformanceLogger.Measure("Temporary folder check"))
                {
                    if (WarnAboutTemporaryFolderStart())
                    {
                        _skipShutdownSequence = true;
                        Current.Shutdown();
                        return;
                    }
                }

                using (StartupPerformanceLogger.Measure("Global exception handling setup"))
                {
                    SetupExceptionHandling();
                }

                using (StartupPerformanceLogger.Measure("Application startup preparation"))
                {
                    PrepareApplicationStartup();
                }

                if (_startupAborted)
                    return;

                // From here on the session counts: a start that finds its marker knows that it
                // ended without finishing its shutdown.
                using (StartupPerformanceLogger.Measure("Session marker"))
                {
                    BeginSessionMarker();
                }

                using (StartupPerformanceLogger.Measure("OSD logging configuration"))
                {
                    try
                    {
                        // Apply the saved selection before Prism creates any native overlay services.
                        new ExtendedOsdLoggingController().ApplyProcessSettings();
                    }
                    catch (Exception ex)
                    {
                        Log.Logger.Warning(ex, "Could not apply the saved OSD logging configuration.");
                    }
                }

                bool showSplash;
                using (StartupPerformanceLogger.Measure("Splash screen initialization"))
                {
                    // A tray/minimized autostart has to stay headless. The configuration
                    // service only exists inside the container, so peek the flag from
                    // the settings file directly.
                    showSplash = !_startupAborted && !PeekStartMinimized();
                    if (showSplash)
                        SplashScreenHost.Show();
                }

                using (StartupPerformanceLogger.Measure("Prism/DryIoc application initialization"))
                {
                    SplashScreenHost.SetStatus("Loading user interface...");
                    DeferMainWindowRestore = showSplash;
                    try
                    {
                        base.OnStartup(e);
                    }
                    // Without a window, the process would stay behind unseen and block every further start.
                    catch (Exception ex) when (Current.MainWindow?.IsVisible != true)
                    {
                        AbortStartup(ex);
                        return;
                    }
                }

                using (StartupPerformanceLogger.Measure("Main window reveal"))
                {
                    RevealMainWindow(showSplash);
                }

                _instanceActivation.Listen(() => Dispatcher.BeginInvoke(() => (Current.MainWindow as Shell)?.BringToFront()));

                using (StartupPerformanceLogger.Measure("Settings file notices"))
                {
                    try
                    {
                        if (Container.Resolve<ISettingsStorage>() is JsonSettingsStorage settingsStorage)
                        {
                            // Once per session: every later failure is only logged.
                            settingsStorage.SaveFailures
                                .Take(1)
                                .Subscribe(_ => Current.Dispatcher.BeginInvoke(
                                    new Action(() => ShowSettingsSaveFailure(settingsStorage.FilePath)),
                                    DispatcherPriority.ApplicationIdle));

                            // Before the questions below are scheduled: they would lie on top of it.
                            if (settingsStorage.DamagedFileCopy != null)
                            {
                                ShowDamagedSettings(settingsStorage.DamagedFileCopy);
                                // Closed from the tray while the message was open.
                                if (Dispatcher.HasShutdownStarted)
                                    return;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Logger.Error(ex, "Error subscribing to failed configuration saves");
                    }
                }

                // Check for conflicting ETW sessions (FrameViewService)
                using (StartupPerformanceLogger.Measure("ETW conflict check scheduling"))
                {
                    try
                    {
                        var appConfiguration = Container.Resolve<IAppConfiguration>();
                        if (!appConfiguration.SuppressFrameViewServiceWarning)
                        {
                            _ = Current.Dispatcher.BeginInvoke(
                                new Action(() => _ = CheckFrameViewServiceAsync(appConfiguration)),
                                DispatcherPriority.ApplicationIdle);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Logger.Error(ex, "Error checking for ETW services");
                    }
                }

                // The portable version ships the Vulkan layers but registers nothing on extraction.
                if (PortableModeDetector.IsPortableMode)
                {
                    using (StartupPerformanceLogger.Measure("Portable Vulkan layer check scheduling"))
                    {
                        try
                        {
                            var appConfiguration = Container.Resolve<IAppConfiguration>();
                            var eventAggregator = Container.Resolve<IEventAggregator>();
                            eventAggregator.GetEvent<PubSubEvent<AppMessages.UnregisterVulkanLayer>>()
                                .Subscribe(message => _ = PortableVulkanLayerPrompt.UnregisterAsync(appConfiguration, eventAggregator),
                                    ThreadOption.UIThread, true);
                            _ = Current.Dispatcher.BeginInvoke(
                                new Action(() => _ = PortableVulkanLayerPrompt.RunAsync(appConfiguration, eventAggregator)),
                                DispatcherPriority.ApplicationIdle);
                        }
                        catch (Exception ex)
                        {
                            Log.Logger.Error(ex, "Error scheduling the portable Vulkan layer check");
                        }
                    }
                }

                using (StartupPerformanceLogger.Measure("Embedded web server task scheduling"))
                {
                    _webServer = new EmbeddedWebServerHost(
                        useRandomPort =>
                        {
                            using (StartupPerformanceLogger.Measure(useRandomPort
                                ? "Embedded web server fallback creation"
                                : "Embedded web server creation"))
                            {
                                return WebserverFactory.CreateWebServer(Container, "http://*", useRandomPort);
                            }
                        },
                        new Microsoft.Extensions.Logging.Logger<EmbeddedWebServerHost>(
                            Container.Resolve<Microsoft.Extensions.Logging.ILoggerFactory>()));

                    // The host's task never faults, so it needs no observer.
                    _ = Task.Run(_webServer.RunAsync);
                }

#if DEBUG
                // Open the debug monitor window in Debug mode (close it again in ApplicationExit):
                //var captureService = Container.Resolve<ICaptureService>();
                //var debugMonitorWindow = new DebugMonitorWindow(captureService);
                //debugMonitorWindow.Show();
#endif

                StartupPerformanceLogger.Complete();
            }
        }

        /// <summary>
        /// Lets the main window appear with its first frame and then closes the splash screen.
        /// <para>
        /// This deliberately does not wait for the sensor service. Hardware detection takes
        /// roughly as long as the entire rest of the startup, and it used to hold the window
        /// back for all of it. The landing page is built for its absence: CPU and GPU identity
        /// arrive on their own once <see cref="ISensorService.SensorServiceCompletionSource"/>
        /// completes, and everything else on it - board, memory, BIOS, OS - needs no sensor
        /// service at all.
        /// </para>
        /// </summary>
        private void RevealMainWindow(bool splashShown)
        {
            if (!splashShown)
                return;

            var window = Current.MainWindow;
            if (!MainWindowShownCloaked || _startupAborted || window == null)
            {
                SplashScreenHost.Close();
                return;
            }

            try
            {
                MainWindowReveal.RevealWhenRendered(window, () =>
                {
                    try
                    {
                        window.Activate();
                    }
                    catch (Exception ex)
                    {
                        Log.Logger.Error(ex, "Error while revealing the main window.");
                    }
                    finally
                    {
                        SplashScreenHost.Close();
                    }
                });
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while revealing the main window.");
                SplashScreenHost.Close();
            }
        }

        /// <summary>
        /// Reads StartMinimized straight from AppSettings.json - at splash time the
        /// container and with it the real configuration service do not exist yet.
        /// When in doubt, show the splash - it closes on its own.
        /// </summary>
        private static bool PeekStartMinimized() => PeekSetting<bool?>("StartMinimized") ?? false;

        /// <summary>
        /// The language of messages before the container exists: the configured one, or the one of Windows
        /// before anything was configured (a freshly extracted folder holds no settings yet).
        /// </summary>
        private static void UseStartupLanguage()
            => CxLang.Instance.SetUiLanguage(PeekSetting<string>("UiLanguage") ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

        /// <summary>
        /// Ends a startup that cannot go on, before there is a log or an exception handler.
        /// </summary>
        private void AbortStartup(string text, string title)
        {
            MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Error);
            _skipShutdownSequence = true;
            Current.Shutdown();
        }

        /// <summary>
        /// Ends a startup that failed before the main window was there.
        /// </summary>
        private void AbortStartup(Exception exception)
        {
            SplashScreenHost.Close();
            LogUnhandledException(exception, "App.OnStartup");

            // The container wraps the error of a service it creates.
            var cause = exception;
            while (cause is not (null or JsonSettingsStorageException))
                cause = cause.InnerException;

            if (cause == null)
            {
                ShowCrashLogUploaderMessagebox();
                return;
            }

            EndSessionMarker();
            UseStartupLanguage();
            AbortStartup(CxLang.Format("Appxaml_SettingsUnreadable01", PathService.GetConfigFolder(), cause.InnerException?.Message),
                CxLang.T("Appxaml_SettingsUnreadableTitle"));
        }

        /// <summary>
        /// Shows why CapFrameX does not run from a temporary folder and how to start it instead.
        /// True when it did, and the start has to be aborted.
        /// </summary>
        private static bool WarnAboutTemporaryFolderStart()
        {
            string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
            try
            {
                if (!TemporaryFolderStart.IsTemporaryFolder(appDirectory))
                    return false;

                Log.Logger.Warning("CapFrameX was started from the temporary folder {Folder}, which archive programs delete while it runs. Asked to extract it first and closing.",
                    appDirectory);

                UseStartupLanguage();
                MessageBox.Show(CxLang.Format("Appxaml_TemporaryFolderStart0", appDirectory.TrimEnd(Path.DirectorySeparatorChar)),
                    CxLang.T("Appxaml_TemporaryFolderTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return true;
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while checking for a start from a temporary folder.");
                return false;
            }
        }

        private const uint MB_YESNO = 0x4, MB_ICONWARNING = 0x30, MB_DEFBUTTON2 = 0x100, MB_SETFOREGROUND = 0x10000, MB_TOPMOST = 0x40000;
        private const int IDYES = 6;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

        /// <summary>
        /// Asks before a staged package is installed. No window exists yet, and a start by the
        /// autostart task may not own the foreground, so the question is topmost: hidden behind other
        /// windows, it would hold the whole start without anything of CapFrameX on screen.
        /// </summary>
        private static bool ConfirmPendingInstall(Version version, PendingInstallQuestion question, Version runningVersion)
        {
            UseStartupLanguage();
            var older = question == PendingInstallQuestion.OlderVersion;
            var text = older
                ? CxLang.Format("Appxaml_InstallOlderVersion01", version, runningVersion)
                : CxLang.Format("Appxaml_InstallUnverifiedVersion01", version, runningVersion);
            var title = older ? CxLang.T("Appxaml_InstallOlderVersionTitle") : CxLang.T("Appxaml_InstallUnverifiedVersionTitle");
            return MessageBoxW(IntPtr.Zero, text, title,
                MB_YESNO | MB_ICONWARNING | MB_DEFBUTTON2 | MB_SETFOREGROUND | MB_TOPMOST) == IDYES;
        }

        /// <summary>
        /// Explains a configuration folder that cannot be written. In the portable version, the
        /// folder is part of the extracted one, which may lie where Controlled folder access
        /// blocks CapFrameX (Documents, Desktop, also in OneDrive).
        /// </summary>
        private static void ShowSettingsSaveFailure(string settingsFile)
        {
            try
            {
                string folder = Path.GetDirectoryName(settingsFile);
                string text = PortableModeDetector.IsPortableMode
                    ? CxLang.Format("Appxaml_SettingsNotSavedPortable0", folder)
                    : CxLang.Format("Appxaml_SettingsNotSavedInstalled0", folder);
                MessageBox.Show(text, CxLang.T("Appxaml_SettingsNotSavedTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while showing the failed configuration save.");
            }
        }

        private static void ShowDamagedSettings(string damagedFileCopy)
        {
            string text = CxLang.Format("Appxaml_SettingsDamaged0", damagedFileCopy);
            string title = CxLang.T("Appxaml_SettingsDamagedTitle");

            // Without an owner, the window that appears at that moment can cover the message.
            if (Current.MainWindow is { IsVisible: true } window && window.WindowState != WindowState.Minimized)
                MessageBox.Show(window, text, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>
        /// Reads one value straight from AppSettings.json, before the container and with it the
        /// configuration service exist. The default of <typeparamref name="T"/> when the file or
        /// the value is missing or unreadable.
        /// </summary>
        private static T PeekSetting<T>(string key)
        {
            try
            {
                var settingsFile = Path.Combine(PathService.GetConfigFolder(), "AppSettings.json");
                if (!File.Exists(settingsFile))
                    return default;

                var settings = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(settingsFile));
                return settings.Value<T>(key);
            }
            catch
            {
                return default;
            }
        }

        private async Task CheckFrameViewServiceAsync(IAppConfiguration appConfiguration)
        {
            try
            {
                var frameViewServiceRunning = await Task.Run(() =>
                    EtwServiceChecker.IsFrameViewServiceRunning(TimeSpan.FromSeconds(2))).ConfigureAwait(false);

                if (!frameViewServiceRunning)
                    return;

                await Current.Dispatcher.InvokeAsync(() =>
                {
                    if (appConfiguration.SuppressFrameViewServiceWarning)
                        return;

                    var result = MessageBox.Show(
                        CxLang.TOrDefault("Appxaml_FrameViewEtwSessionDetected",
                            "FrameViewService ETW session detected.\n\n" +
                            "The NVIDIA FrameView SDK is currently running an ETW trace session that may conflict with PresentMon. " +
                            "If CapFrameX does not show performance metrics during capture, consider uninstalling the NVIDIA FrameView SDK.\n\n" +
                            "Click 'Yes' to continue and show this warning again next time.\n" +
                            "Click 'No' to continue and never show this warning again."),
                        CxLang.TOrDefault("Appxaml_EtwSessionConflictDetected", "ETW Session Conflict Detected"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);

                    if (result == MessageBoxResult.No)
                    {
                        appConfiguration.SuppressFrameViewServiceWarning = true;
                    }
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error checking for ETW services");
            }
        }

        private void SetupExceptionHandling()
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                LogUnhandledException((Exception)e.ExceptionObject, "AppDomain.CurrentDomain.UnhandledException");
                ShowCrashLogUploaderMessagebox();
            };
            DispatcherUnhandledException += (s, e) =>
            {
                // The topmost splash must never mask an error state.
                SplashScreenHost.Close();
                LogUnhandledException(e.Exception, "Application.Current.DispatcherUnhandledException");
                e.Handled = true;
            };

            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                LogUnhandledException(e.Exception, "TaskScheduler.UnobservedTaskException");
                e.SetObserved();
            };
        }

        private void LogUnhandledException(Exception exception, string source)
        {
            string message = $"Unhandled exception ({source})";
            try
            {
                System.Reflection.AssemblyName assemblyName = System.Reflection.Assembly.GetExecutingAssembly().GetName();
                message = string.Format("Unhandled exception in {0} v{1}", assemblyName.Name, assemblyName.Version);
            }
            catch (Exception ex)
            {
                Log.Logger.Fatal(ex, "Exception in LogUnhandledException");
            }
            finally
            {
                Log.Logger.Fatal(exception, message);
            }
        }

        private void ShowCrashLogUploaderMessagebox()
        {
            // The topmost splash must never sit above the crash dialog.
            SplashScreenHost.Close();

            try
            {
                if (MessageBox.Show(
                    CxLang.TOrDefault("Appxaml_AnUnexpectedErrorOccuredDo", "An unexpected error occurred. Do you want to upload the CapFrameX Log for further analysis?"),
                    CxLang.TOrDefault("Appxaml_FatalError", "Fatal Error"),
                    MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    UploadCrashLog();
                }
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "The log could not be uploaded.");
            }
            finally
            {
                Current.Shutdown();
            }
        }

        private static void UploadCrashLog()
        {
            using (var client = new HttpClient()
            {
                BaseAddress = new Uri(ConfigurationManager.AppSettings["WebserviceUri"])
            })
            {
                var loggerEvents = InMemorySink.LogEvents;
                client.DefaultRequestHeaders.AddCXClientUserAgent();

                var content = new StringContent(JsonConvert.SerializeObject(loggerEvents));
                content.Headers.ContentType.MediaType = "application/json";
                var response = client.PostAsync("crashlogs", content).GetAwaiter().GetResult();
                var reportId = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

                Log.Logger.Information("Uploading Logs. Report-ID is {reportId}", reportId);
                MessageBox.Show(string.Format(CxLang.TOrDefault("Appxaml_YourReportIdIs0",
                    "Your Report-ID is {0}.\nPlease include this Id in your support inquiry. Visit https://www.capframex.com/support for further information."), reportId));
                LinkLauncher.Open(string.Format(ConfigurationManager.AppSettings.Get("ContactFormUriTemplate"),
                    HttpUtility.UrlEncode($"Crashlog-Report: {reportId}"),
                    HttpUtility.UrlEncode($@"Dear CapframeX Team,
                    I encountered a fatal Crash.
                    Please have a look at the Crashlog with Id {reportId}.

                    <<< Please describe briefly what you did when the error occurred >>>

                    Feel free to contact me by mail."),
                    string.Empty));
            }
        }

        private void ApplicationExit(object sender, ExitEventArgs e)
        {
            _instanceActivation?.Dispose();
            _mutex?.Dispose();

            if (!_isSingleInstance || _skipShutdownSequence)
                return;

            SetSessionPhase(SessionPhase.ShuttingDown);

            // The in-game hook disables itself when it sees CapFrameX exit (it holds a SYNCHRONIZE
            // handle to this process, polled from its Present hook). Until then it draws whatever
            // the feeds still offer, so withdraw the renderers before anything else: stopping
            // PresentMon or the sensors can drop the tile design while the row feed stays valid,
            // and the hook would show the row overlay until the process is gone.
            ShutdownOverlayRenderers();

            // The witness' count of hotkey presses the hook dispatched or missed this session.
            try
            {
                HotkeyDictionaryBuilder.LogSessionSummary();
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while logging the hotkey summary.");
            }

            // A record rewrite truncates the file first; a cut-off one would lose the record.
            try
            {
                if (!Container.Resolve<RecordWriteQueue>().WaitForPendingWrites(TimeSpan.FromSeconds(10)))
                    Log.Logger.Warning("Record files were still being written at exit.");
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while waiting for record files to be written.");
            }

            // The record index is written a moment after its last change; write what is pending.
            try
            {
                Container.Resolve<RecordInfoIndex>().Flush();
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while writing the record index.");
            }

            try
            {
                PresentMonCaptureService.TryKillPresentMon();
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while shutting down PresentMon.");
            }

            try
            {
                var sensorService = Container.Resolve<ISensorService>();
                sensorService?.ShutdownSensorService();
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while shutting down the sensor service.");
            }

            try
            {
                var overlayService = Container.Resolve<IOverlayService>();
                overlayService?.ShutdownOverlayService();
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while shutting down the overlay service.");
            }

            try
            {
                var rtssService = Container.Resolve<IRTSSService>();
                rtssService?.ClearOSD();
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while shutting down the RTSS service.");
            }

            try
            {
                var pmdDriver = Container.Resolve<IPoweneticsDriver>();
                pmdDriver?.Disconnect();
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while shutting down the PMD driver.");
            }

            try
            {
                var benchlabSerivce = Container.Resolve<IBenchlabService>();
                benchlabSerivce?.ShutDownService();
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while stopping the BENCHLAB service.");
            }

            try
            {
                _webServer?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while shutting down the web server.");
            }

            // The last step: a session whose marker survives did not get this far.
            EndSessionMarker();
        }

        /// <summary>
        /// Writes the marker of this session and, when an earlier session left its own behind,
        /// reports in the background how that one ended. A native crash or a stack overflow end
        /// CapFrameX before the crash dialog or a log line, so the Windows event log is the only
        /// record of the module and the exception code (<see cref="UnexpectedExitReport"/>).
        /// </summary>
        private void BeginSessionMarker()
        {
            if (_logDirectory == null)
                return;

            try
            {
                _sessionMarkerFile = new SessionMarkerFile(_logDirectory);

                SessionMarker previous = null;
                try
                {
                    previous = _sessionMarkerFile.Read();
                }
                catch (Exception ex)
                {
                    Log.Logger.Warning(ex, "The marker of the previous session could not be read.");
                }

                using (var process = Process.GetCurrentProcess())
                {
                    _sessionMarker = new SessionMarker(process.Id, process.StartTime.ToUniversalTime(),
                        System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown",
                        SessionPhase.Running);
                }
                _sessionMarkerFile.Write(_sessionMarker);

                if (previous != null)
                {
                    string executableName = Path.GetFileName(Environment.ProcessPath) ?? "CapFrameX.exe";
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            UnexpectedExitReport.Write(Log.Logger, previous, executableName, UnexpectedExitReport.ReadEvents);
                        }
                        catch (Exception ex)
                        {
                            Log.Logger.Error(ex, "Error while reporting how the previous session ended.");
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                Log.Logger.Warning(ex, "The session marker could not be written.");
                _sessionMarkerFile = null;
            }
        }

        /// <summary>
        /// Records what the session does in its marker. A Windows shutdown stays recorded, so the
        /// next start does not take the end Windows forced for a failed shutdown of CapFrameX.
        /// </summary>
        private void SetSessionPhase(SessionPhase phase)
        {
            if (_sessionMarkerFile == null || _sessionMarker == null
                || _sessionMarker.Phase == SessionPhase.WindowsSessionEnding)
                return;

            try
            {
                _sessionMarker = _sessionMarker with { Phase = phase };
                _sessionMarkerFile.Write(_sessionMarker);
            }
            catch (Exception ex)
            {
                Log.Logger.Warning(ex, "The session marker could not be updated.");
            }
        }

        private void EndSessionMarker()
        {
            if (_sessionMarkerFile == null)
                return;

            try
            {
                _sessionMarkerFile.Delete();
            }
            catch (Exception ex)
            {
                Log.Logger.Warning(ex, "The session marker could not be deleted.");
            }
        }

        /// <summary>
        /// Windows ends the user session and may end CapFrameX before its shutdown finishes.
        /// </summary>
        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            SetSessionPhase(SessionPhase.WindowsSessionEnding);
            base.OnSessionEnding(e);
        }

        private void PrepareApplicationStartup()
        {
            using (StartupPerformanceLogger.Measure("Administrator privilege check"))
            {
                if (!IsAdministrator)
                {
                    MessageBox.Show("Run CapFrameX as administrator. Right click on desktop shortcut" + Environment.NewLine
                        + "and got to Properties -> Shortcut -> Advanced then check option Run as administrator.");
                    _startupAborted = true;
                    _skipShutdownSequence = true;
                    Current.Shutdown();
                    return;
                }
            }

            // Skip config migration in portable mode - only relevant for installed mode upgrades
            using (StartupPerformanceLogger.Measure("Legacy configuration migration"))
            {
                if (!PortableModeDetector.IsPortableMode)
                {
                    // unify old config folders
                    try
                    {
                        var configFolderV1 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                                @"CapFrameX\Configuration\");
                        var configFolderV2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                @"CapFrameX\Configuration\");

                        if (!Directory.Exists(configFolderV2))
                        {
                            Directory.CreateDirectory(configFolderV2);
                        }

                        if (Directory.Exists(configFolderV1))
                        {
                            var oldSettingsFileName = Path.Combine(configFolderV1, "settings.json");
                            var newSettingsFileName = Path.Combine(configFolderV1, "AppSettings.json");
                            if (File.Exists(oldSettingsFileName))
                            {
                                if (!File.Exists(newSettingsFileName))
                                    File.Move(oldSettingsFileName, newSettingsFileName);

                                File.Delete(oldSettingsFileName);
                            }

                            CleanupOldConfigStorage(configFolderV1, configFolderV2);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Logger.Error(ex, "Error while creating config folder.");
                    }
                }
            }

            // create capture folder
            using (StartupPerformanceLogger.Measure("Capture directory initialization"))
            {
                try
                {
                    string captureFolder = PathService.GetCapturesFolder();
                    if (!Directory.Exists(captureFolder))
                    {
                        Directory.CreateDirectory(captureFolder);
                    }
                }
                catch (Exception ex)
                {
                    Log.Logger.Error(ex, "Error while creating capture folder.");
                }
            }
        }

        private void CleanupOldConfigStorage(string configFolderV1, string configFolderV2)
        {
            try
            {
                var oldAppSettingsFileName = Path.Combine(configFolderV1, "AppSettings.json");
                var oldOverlayEntryConfiguration_0FileName = Path.Combine(configFolderV1, "OverlayEntryConfiguration_0.json");
                var oldOverlayEntryConfiguration_1FileName = Path.Combine(configFolderV1, "OverlayEntryConfiguration_1.json");
                var oldOverlayEntryConfiguration_2FileName = Path.Combine(configFolderV1, "OverlayEntryConfiguration_2.json");
                var oldProcessesFileName = Path.Combine(configFolderV1, "Processes.json");
                var oldSensorEntryConfigurationFileName = Path.Combine(configFolderV1, "SensorEntryConfiguration.json");

                var newAppSettingsFileName = Path.Combine(configFolderV2, "AppSettings.json");
                var newOverlayEntryConfiguration_0FileName = Path.Combine(configFolderV2, "OverlayEntryConfiguration_0.json");
                var newOverlayEntryConfiguration_1FileName = Path.Combine(configFolderV2, "OverlayEntryConfiguration_1.json");
                var newOverlayEntryConfiguration_2FileName = Path.Combine(configFolderV2, "OverlayEntryConfiguration_2.json");
                var newProcessesFileName = Path.Combine(configFolderV2, "Processes.json");
                var newSensorEntryConfigurationFileName = Path.Combine(configFolderV2, "SensorEntryConfiguration.json");

                if (File.Exists(oldAppSettingsFileName))
                {
                    if (!File.Exists(newAppSettingsFileName))
                        File.Move(oldAppSettingsFileName, newAppSettingsFileName);

                    File.Delete(oldAppSettingsFileName);
                }

                if (File.Exists(oldOverlayEntryConfiguration_0FileName))
                {
                    if (!File.Exists(newOverlayEntryConfiguration_0FileName))
                        File.Move(oldOverlayEntryConfiguration_0FileName, newOverlayEntryConfiguration_0FileName);

                    File.Delete(oldOverlayEntryConfiguration_0FileName);
                }

                if (File.Exists(oldOverlayEntryConfiguration_1FileName))
                {
                    if (!File.Exists(newOverlayEntryConfiguration_1FileName))
                        File.Move(oldOverlayEntryConfiguration_1FileName, newOverlayEntryConfiguration_1FileName);

                    File.Delete(oldOverlayEntryConfiguration_1FileName);
                }

                if (File.Exists(oldOverlayEntryConfiguration_2FileName))
                {
                    if (!File.Exists(newOverlayEntryConfiguration_2FileName))
                        File.Move(oldOverlayEntryConfiguration_2FileName, newOverlayEntryConfiguration_2FileName);

                    File.Delete(oldOverlayEntryConfiguration_2FileName);
                }

                if (File.Exists(oldProcessesFileName))
                {
                    if (!File.Exists(newProcessesFileName))
                        File.Move(oldProcessesFileName, newProcessesFileName);

                    File.Delete(oldProcessesFileName);
                }

                if (File.Exists(oldSensorEntryConfigurationFileName))
                {
                    if (!File.Exists(newSensorEntryConfigurationFileName))
                        File.Move(oldSensorEntryConfigurationFileName, newSensorEntryConfigurationFileName);

                    File.Delete(oldSensorEntryConfigurationFileName);
                }

                Directory.Delete(configFolderV1);
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while moving old config files.");
            }
        }

        public static bool IsAdministrator =>
            new WindowsPrincipal(WindowsIdentity.GetCurrent())
            .IsInRole(WindowsBuiltInRole.Administrator);

        private static void InitializeLogger()
        {
            string logPath = PathService.GetLogsFolder();

            // Ensure log directory exists
            using (StartupPerformanceLogger.Measure("Log directory initialization"))
            {
                if (!Directory.Exists(logPath))
                    Directory.CreateDirectory(logPath);
            }
            _logDirectory = logPath;

            using (StartupPerformanceLogger.Measure("Serilog pipeline creation"))
            {
                Log.Logger = ApplicationLogging.CreateLogger(logPath);
            }

#if DEBUG
            // Binding failures, with a snapshot of the data grids for lost ancestors; the
            // debugger output has the message alone.
            BindingFailureLog.Attach();
#endif
        }

    }
}
