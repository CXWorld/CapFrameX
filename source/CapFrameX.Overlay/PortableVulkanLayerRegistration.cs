using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CapFrameX.Overlay
{
    /// <param name="CopyProblem">Why the protected copy could not be prepared; null when it was, and the script ran.</param>
    public sealed record PortableVulkanLayerResult(bool Succeeded, string CopyProblem, VulkanLayerScriptResult Script);

    /// <summary>
    /// Registers and unregisters the Vulkan layers of the portable version. Either way the script runs from the
    /// protected copy (<see cref="PortableVulkanLayerCopy"/>), since it runs elevated. Copies are only deleted
    /// once the registry no longer names them: a failed script leaves, or restores, the former registration.
    /// </summary>
    public static class PortableVulkanLayerRegistration
    {
        internal delegate string PrepareCopy(string layerFolder, out string problem);

        /// <summary>
        /// True when games may load layers this or another portable version registered.
        /// </summary>
        public static bool IsRegistered(string appDirectory)
        {
            return IsRegistered(VulkanLayerRegistrationProbe.ReadRegistrations(),
                PortableVulkanLayerCheck.GetLayerFolder(appDirectory), PortableVulkanLayerCopy.GetRoot());
        }

        public static PortableVulkanLayerResult Register(string appDirectory, TimeSpan timeout)
        {
            return Register(PortableVulkanLayerCheck.GetLayerFolder(appDirectory), PortableVulkanLayerCopy.Prepare,
                script => VulkanLayerRegistrationScript.Run(script, timeout),
                () => PortableVulkanLayerCheck.Assess(appDirectory, out _)?.Action == PortableVulkanLayerAction.None,
                PortableVulkanLayerCopy.RemoveCopies);
        }

        public static PortableVulkanLayerResult Unregister(string appDirectory, TimeSpan timeout)
        {
            string layerFolder = PortableVulkanLayerCheck.GetLayerFolder(appDirectory);
            return Unregister(layerFolder, PortableVulkanLayerCopy.Prepare,
                script => VulkanLayerRegistrationScript.Run(script, timeout, "-Unregister", "-LayerFolder", layerFolder),
                () => IsRegistered(appDirectory),
                PortableVulkanLayerCopy.RemoveCopies);
        }

        internal static bool IsRegistered(IEnumerable<VulkanLayerRegistryEntry> entries, string layerFolder, string copyRoot)
        {
            return entries.Any(entry => entry.Location != VulkanLayerRegistryLocation.CurrentUser
                && (IsInFolder(entry.ManifestPath, layerFolder) || IsInFolder(entry.ManifestPath, copyRoot)));
        }

        internal static PortableVulkanLayerResult Register(string layerFolder, PrepareCopy prepare,
            Func<string, VulkanLayerScriptResult> runScript, Func<bool> isRegistered, Action<string> removeCopiesExcept)
        {
            string copy = prepare(layerFolder, out string problem);
            if (copy is null)
                return new PortableVulkanLayerResult(false, problem, null);

            var script = runScript(Path.Combine(copy, PortableVulkanLayerCheck.ScriptFileName));
            bool succeeded = script.ExitCode == 0 && isRegistered();
            if (succeeded)
                removeCopiesExcept(copy);

            return new PortableVulkanLayerResult(succeeded, null, script);
        }

        internal static PortableVulkanLayerResult Unregister(string layerFolder, PrepareCopy prepare,
            Func<string, VulkanLayerScriptResult> runScript, Func<bool> isRegistered, Action<string> removeCopiesExcept)
        {
            string copy = prepare(layerFolder, out string problem);
            if (copy is null)
                return new PortableVulkanLayerResult(false, problem, null);

            var script = runScript(Path.Combine(copy, PortableVulkanLayerCheck.ScriptFileName));
            bool succeeded = script.ExitCode == 0 && !isRegistered();
            if (succeeded)
                removeCopiesExcept(null);

            return new PortableVulkanLayerResult(succeeded, null, script);
        }

        private static bool IsInFolder(string path, string folder)
        {
            try
            {
                return Path.GetFullPath(path).StartsWith(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
