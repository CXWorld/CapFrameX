using CapFrameX.Contracts.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.IO;

namespace CapFrameX.Configuration
{
    /// <summary>
    /// Service for resolving application paths. Supports both installed and portable modes.
    /// </summary>
    public class PathService : IPathService
    {
        private readonly ILogger<PathService> _logger;

        public bool IsPortableMode { get; }
        public string ConfigFolder { get; }
        public string CapturesFolder { get; }
        public string ScreenshotsFolder { get; }
        public string LogsFolder { get; }
        public string CloudFolder { get; }
        public string UpdatesFolder { get; } = GetUpdatesFolder();

        // Static, because App.OnStartup needs these folders before the container exists: the log, the capture
        // folder, single settings, and a staged update, whose installer replaces the files of the running app.
        // They are valid after PortableModeDetector.Initialize.

        public static string GetConfigFolder()
            => PortablePaths != null
                ? ResolveAppPath(PortablePaths.Config)
                : Path.Combine(AppDataFolder, "CapFrameX", "Configuration");

        public static string GetCapturesFolder()
            => PortablePaths != null
                ? ResolveAppPath(PortablePaths.Captures)
                : Path.Combine(DocumentsFolder, "CapFrameX", "Captures");

        public static string GetLogsFolder()
            => PortablePaths != null
                ? ResolveAppPath(PortablePaths.Logs)
                : Path.Combine(AppDataFolder, "CapFrameX", "Logs");

        public static string GetUpdatesFolder()
            => PortablePaths != null
                ? ResolveAppPath("Updates")
                : Path.Combine(AppDataFolder, "CapFrameX", "Updates");

        internal static string ResolveAppPath(string path)
            => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path));

        private static PortablePathConfig PortablePaths
            => PortableModeDetector.IsPortableMode ? PortableModeDetector.Config.Paths : null;

        private static string AppDataFolder => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        private static string DocumentsFolder => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        public PathService(ILogger<PathService> logger)
        {
            _logger = logger;
            IsPortableMode = PortableModeDetector.IsPortableMode;
            _logger.LogInformation("Running in {Mode} mode", IsPortableMode ? "portable" : "installed");

            ConfigFolder = GetConfigFolder();
            CapturesFolder = GetCapturesFolder();
            LogsFolder = GetLogsFolder();
            ScreenshotsFolder = PortablePaths != null
                ? ResolveAppPath(PortablePaths.Screenshots)
                : Path.Combine(DocumentsFolder, "CapFrameX", "Screenshots");
            CloudFolder = PortablePaths != null
                ? ResolveAppPath(PortablePaths.Cloud)
                : Path.Combine(CapturesFolder, "Cloud");

            _logger.LogInformation("ConfigFolder: {ConfigFolder}", ConfigFolder);
            _logger.LogInformation("CapturesFolder: {CapturesFolder}", CapturesFolder);
            _logger.LogInformation("ScreenshotsFolder: {ScreenshotsFolder}", ScreenshotsFolder);
            _logger.LogInformation("LogsFolder: {LogsFolder}", LogsFolder);
            _logger.LogInformation("CloudFolder: {CloudFolder}", CloudFolder);
            _logger.LogInformation("UpdatesFolder: {UpdatesFolder}", UpdatesFolder);
        }

        public string ResolvePath(string relativePath)
            => string.IsNullOrWhiteSpace(relativePath) ? AppDomain.CurrentDomain.BaseDirectory : ResolveAppPath(relativePath);

        public void EnsureDirectoriesExist()
        {
            try
            {
                if (!Directory.Exists(ConfigFolder))
                {
                    Directory.CreateDirectory(ConfigFolder);
                    _logger.LogInformation("Created directory: {ConfigFolder}", ConfigFolder);
                }

                if (!Directory.Exists(CapturesFolder))
                {
                    Directory.CreateDirectory(CapturesFolder);
                    _logger.LogInformation("Created directory: {CapturesFolder}", CapturesFolder);
                }

                if (!Directory.Exists(ScreenshotsFolder))
                {
                    Directory.CreateDirectory(ScreenshotsFolder);
                    _logger.LogInformation("Created directory: {ScreenshotsFolder}", ScreenshotsFolder);
                }

                if (!Directory.Exists(LogsFolder))
                {
                    Directory.CreateDirectory(LogsFolder);
                    _logger.LogInformation("Created directory: {LogsFolder}", LogsFolder);
                }

                if (!Directory.Exists(CloudFolder))
                {
                    Directory.CreateDirectory(CloudFolder);
                    _logger.LogInformation("Created directory: {CloudFolder}", CloudFolder);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create required directories");
                throw;
            }
        }

        public string ResolveDocumentsPlaceholder(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            // Check for Cloud subfolder first (more specific match)
            if (path.Contains(@"MyDocuments\CapFrameX\Captures\Cloud"))
            {
                return CloudFolder;
            }

            // Check for Captures folder
            if (path.Contains(@"MyDocuments\CapFrameX\Captures"))
            {
                return CapturesFolder;
            }

            // Check for Screenshots folder
            if (path.Contains(@"MyDocuments\CapFrameX\Screenshots"))
            {
                return ScreenshotsFolder;
            }

            // No placeholder found, return path as-is
            return path;
        }
    }
}
