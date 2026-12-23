#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Overlay;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// The registration of CapFrameX's Vulkan layer in the registry, read as the Vulkan loader reads it. This only looks:
/// registering the layer changes the PC and is the installer's.
/// </summary>
internal static class LayerRegistration
{
    /// <summary>Why Vulkan games do not get the layer; <c>null</c> where games of both kinds do.</summary>
    public static string? FindProblem() => Describe(VulkanLayerRegistrationProbe.ReadRegistrations);

    /// <inheritdoc cref="FindProblem" />
    internal static string? Describe(Func<IReadOnlyList<VulkanLayerRegistryEntry>> read)
    {
        IReadOnlyList<VulkanLayerRegistryEntry> entries;

        try
        {
            entries = read();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return $"The registration of CapFrameX's Vulkan layer could not be read: {exception.Message}";
        }

        var status = VulkanLayerRegistrationProbe.Classify(entries.ToList());

        return status.State switch
        {
            VulkanLayerRegistrationState.Registered => null,
            VulkanLayerRegistrationState.NotRegistered =>
                "CapFrameX's Vulkan layer is not registered on this PC, so no Vulkan game loads it. Repair the installation of CapFrameX.",
            VulkanLayerRegistrationState.Incomplete =>
                "The game has not loaded CapFrameX's Vulkan layer, which is registered for "
                + (VulkanLayerRegistrationProbe.VisibleTo(entries, VulkanLayerLibraryBitness.X64).Any() ? "64-bit" : "32-bit")
                + " games only.",
            _ => $"The registration of CapFrameX's Vulkan layer is damaged, and games may not load it. Repair the installation of CapFrameX. ({Flat(status.Detail)})",
        };
    }

    private static string Flat(string? detail) =>
        string.Join("; ", (detail ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
