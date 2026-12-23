using Newtonsoft.Json;
using System;
using System.IO;

namespace CapFrameX.Configuration
{
    /// <summary>
    /// Static class for detecting portable mode on application startup.
    /// Must be initialized early in the application lifecycle before DI container setup.
    /// </summary>
    public static class PortableModeDetector
    {
        private const string PortableConfigFileName = "portable.json";

        private static bool _initialized;
        private static readonly object _lock = new object();

        /// <summary>
        /// Gets whether the application is running in portable mode.
        /// </summary>
        public static bool IsPortableMode { get; private set; }

        /// <summary>
        /// Gets the portable configuration. Null if not in portable mode.
        /// </summary>
        public static PortableConfig Config { get; private set; }

        /// <summary>
        /// Gets the path to the portable.json file.
        /// </summary>
        public static string PortableConfigPath { get; private set; }

        /// <summary>
        /// Why portable.json could not be used; null when it was read or does not exist. CapFrameX must not
        /// start then: installed mode would use other settings and captures than the ones of this folder.
        /// </summary>
        public static string LoadError { get; private set; }

        /// <summary>
        /// Initializes portable mode detection. Should be called early in application startup.
        /// Thread-safe and idempotent - multiple calls will not re-initialize.
        /// </summary>
        public static void Initialize()
        {
            if (_initialized) return;

            lock (_lock)
            {
                if (_initialized) return;

                PortableConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, PortableConfigFileName);
                Config = Read(PortableConfigPath, out string error);
                LoadError = error;
                IsPortableMode = Config != null;

                _initialized = true;
            }
        }

        /// <summary>
        /// Reads a portable.json. Null without an <paramref name="error"/> when the file does not exist or
        /// switches portable mode off.
        /// </summary>
        internal static PortableConfig Read(string path, out string error)
        {
            error = null;
            if (!File.Exists(path))
                return null;

            try
            {
                var config = JsonConvert.DeserializeObject<PortableConfig>(File.ReadAllText(path))
                    ?? throw new JsonException("The file is empty.");
                if (!config.Portable)
                    return null;

                ApplyDefaultPaths(config);
                foreach (string folder in new[] { config.Paths.Config, config.Paths.Captures, config.Paths.Screenshots,
                    config.Paths.Logs, config.Paths.Cloud })
                {
                    PathService.ResolveAppPath(folder);
                }

                return config;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        private static void ApplyDefaultPaths(PortableConfig config)
        {
            var defaults = new PortablePathConfig();
            config.Paths ??= defaults;

            if (string.IsNullOrWhiteSpace(config.Paths.Config))
                config.Paths.Config = defaults.Config;

            if (string.IsNullOrWhiteSpace(config.Paths.Captures))
                config.Paths.Captures = defaults.Captures;

            if (string.IsNullOrWhiteSpace(config.Paths.Screenshots))
                config.Paths.Screenshots = defaults.Screenshots;

            if (string.IsNullOrWhiteSpace(config.Paths.Logs))
                config.Paths.Logs = defaults.Logs;

            if (string.IsNullOrWhiteSpace(config.Paths.Cloud))
                config.Paths.Cloud = defaults.Cloud;
        }
    }
}
