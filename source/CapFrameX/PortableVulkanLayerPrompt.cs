using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Localization;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Overlay;
using Prism.Events;
using Serilog;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace CapFrameX
{
    /// <summary>
    /// Offers to register the Vulkan layers at the start of the portable version, which writes no
    /// registry values on its own (<see cref="PortableVulkanLayerCheck"/>). The script runs with the
    /// rights of CapFrameX, which always runs elevated, so it needs no UAC prompt
    /// (<see cref="VulkanLayerRegistrationScript"/>). It registers a copy in a folder only administrators
    /// can change (<see cref="PortableVulkanLayerCopy"/>), never the layers of this folder, which may lie
    /// anywhere. A declined offer comes back only once the layers of this folder or their registration change.
    /// </summary>
    internal static class PortableVulkanLayerPrompt
    {
        private static readonly TimeSpan ScriptTimeout = TimeSpan.FromSeconds(60);

        /// <summary>
        /// Starts on the UI thread; the checks and the script run on the thread pool.
        /// </summary>
        public static async Task RunAsync(IAppConfiguration appConfiguration, IEventAggregator eventAggregator)
        {
            try
            {
                string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
                string scriptPath = PortableVulkanLayerCheck.GetScriptPath(appDirectory);

                var assessment = await Task.Run(() => Assess(appDirectory));
                if (assessment == null || assessment.Action == PortableVulkanLayerAction.None)
                    return;

                if (string.Equals(assessment.Signature, appConfiguration.DeclinedPortableVulkanLayerSignature, StringComparison.Ordinal))
                {
                    Log.Logger.Information("Portable Vulkan layer: {Action} needed, declined before for these registrations.", assessment.Action);
                    return;
                }

                if (!File.Exists(scriptPath))
                {
                    Log.Logger.Warning("Portable Vulkan layer: {Action} needed, but {Script} is missing.", assessment.Action, scriptPath);
                    return;
                }

                Log.Logger.Information("Portable Vulkan layer: {Action} needed. Registered now:{NewLine}{Detail}",
                    assessment.Action, Environment.NewLine, assessment.Detail);

                string copyRoot = PortableVulkanLayerCopy.GetRoot();
                string question = assessment.Action == PortableVulkanLayerAction.Install
                    ? CxLang.Format("PortableVulkanLayerPrompt_Install01", copyRoot, PortableVulkanLayerCheck.ScriptFileName)
                    : CxLang.Format("PortableVulkanLayerPrompt_Update012", assessment.Detail, copyRoot, PortableVulkanLayerCheck.ScriptFileName);

                if (MessageBox.Show(question, CxLang.T("PortableVulkanLayerPrompt_Title"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    appConfiguration.DeclinedPortableVulkanLayerSignature = assessment.Signature;
                    Log.Logger.Information("Portable Vulkan layer: the user declined the registration.");
                    return;
                }

                var result = await Task.Run(() => PortableVulkanLayerRegistration.Register(appDirectory, ScriptTimeout));
                var after = await Task.Run(() => Assess(appDirectory));
                PublishRegistrationChanged(eventAggregator);

                if (result.Succeeded)
                {
                    Log.Logger.Information("Portable Vulkan layer: registered.{NewLine}{Report}", Environment.NewLine, CreateReport(result, after));
                    MessageBox.Show(CxLang.T("PortableVulkanLayerPrompt_Registered"), CxLang.T("PortableVulkanLayerPrompt_Title"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                LogFailure("registration", result, after);
                MessageBox.Show(CxLang.Format("PortableVulkanLayerPrompt_Failed0", GetFailureReason(result, after)),
                    CxLang.T("PortableVulkanLayerPrompt_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while checking the Vulkan layer registration of the portable version.");
            }
        }

        /// <summary>
        /// Removes the registration of the portable layers, which outlives the portable folder, after asking.
        /// </summary>
        public static async Task UnregisterAsync(IAppConfiguration appConfiguration, IEventAggregator eventAggregator)
        {
            try
            {
                string title = CxLang.T("PortableVulkanLayerPrompt_Title");
                if (MessageBox.Show(CxLang.T("PortableVulkanLayerPrompt_Unregister"), title,
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;

                string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
                var result = await Task.Run(() => PortableVulkanLayerRegistration.Unregister(appDirectory, ScriptTimeout));
                var after = await Task.Run(() => Assess(appDirectory));
                PublishRegistrationChanged(eventAggregator);

                if (result.Succeeded)
                {
                    // Or the next start would offer the registration the user just removed.
                    if (after != null)
                        appConfiguration.DeclinedPortableVulkanLayerSignature = after.Signature;

                    Log.Logger.Information("Portable Vulkan layer: unregistered.{NewLine}{Report}", Environment.NewLine, CreateReport(result, after));
                    MessageBox.Show(CxLang.T("PortableVulkanLayerPrompt_Unregistered"), title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                LogFailure("removal of the registration", result, after);
                MessageBox.Show(CxLang.Format("PortableVulkanLayerPrompt_UnregisterFailed0", GetFailureReason(result, after)),
                    title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                Log.Logger.Error(ex, "Error while removing the Vulkan layer registration of the portable version.");
            }
        }

        // Also after a failure: a timed-out script may have changed some of the values.
        private static void PublishRegistrationChanged(IEventAggregator eventAggregator)
            => eventAggregator.GetEvent<PubSubEvent<AppMessages.VulkanLayerRegistrationChanged>>()
                .Publish(new AppMessages.VulkanLayerRegistrationChanged());

        private static string CreateReport(PortableVulkanLayerResult result, PortableVulkanLayerAssessment after)
            => string.Join(Environment.NewLine,
                new[] { result.CopyProblem, result.Script?.Output, result.Script?.Error, "Registered now:", after?.Detail }
                    .Where(part => !string.IsNullOrWhiteSpace(part))
                    .Select(part => part.TrimEnd()));

        private static void LogFailure(string step, PortableVulkanLayerResult result, PortableVulkanLayerAssessment after)
            => Log.Logger.Warning("Portable Vulkan layer: {Step} failed (exit code {ExitCode}, timed out {TimedOut}).{NewLine}{Report}",
                step, result.Script?.ExitCode, result.Script?.TimedOut, Environment.NewLine, CreateReport(result, after));

        private static string GetFailureReason(PortableVulkanLayerResult result, PortableVulkanLayerAssessment after)
        {
            if (result.CopyProblem != null)
                return result.CopyProblem;

            return result.Script.TimedOut
                ? CxLang.Format("PortableVulkanLayerPrompt_ScriptTimedOut0", (int)ScriptTimeout.TotalSeconds)
                : LastLine(result.Script.Error) ?? after?.Detail ?? $"exit code {result.Script.ExitCode}";
        }

        private static PortableVulkanLayerAssessment Assess(string appDirectory)
        {
            var assessment = PortableVulkanLayerCheck.Assess(appDirectory, out string problem);
            if (assessment == null)
                Log.Logger.Warning("Portable Vulkan layer: not checked, {Problem}.", problem);
            return assessment;
        }

        private static string LastLine(string text)
            => text?.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .LastOrDefault(line => line.Length > 0);
    }
}
