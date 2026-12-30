using System.Collections.Generic;
using System.IO;
using CapFrameX.Setup.Actions;

namespace CapFrameX.Setup.Actions.Tests;

/// <summary>What of 1.x is tidied up, and that nothing else is touched.</summary>
public sealed class LeftoversTests
{
    private readonly List<string> _log = [];

    [Fact]
    public void Every_registration_of_our_layer_goes_and_nobody_elses()
    {
        using var hives = new Hives();

        foreach (var name in new[]
        {
            @"C:\Program Files\CapFrameX\vulkan\cfx_osd_vklayer.json",
            @"C:\Program Files (x86)\CapFrameX\vulkan\cfx_osd_vklayer_v1.json",
            @"D:/build/CFX_OSD_VKLAYER.JSON",
            @"C:\Program Files\RivaTuner Statistics Server\Vulkan\RTSSVkLayer64.json",
            @"C:\cfx_osd_vklayer\other.json",
            "<not|a path>",
        })
        {
            hives.Set("machine", Leftovers.ImplicitLayers, name, 0);
        }

        using var machine = hives.Of("machine");
        Leftovers.RemoveLayers(machine, _log.Add);

        Assert.Equal(
            new[] { "<not|a path>", @"C:\cfx_osd_vklayer\other.json", @"C:\Program Files\RivaTuner Statistics Server\Vulkan\RTSSVkLayer64.json" },
            Sorted(hives.Names("machine", Leftovers.ImplicitLayers)));
        Assert.Equal(3, _log.Count);
    }

    [Fact]
    public void Where_no_layer_was_ever_registered_nothing_is_made()
    {
        using var hives = new Hives();
        using var machine = hives.Of("machine");

        Leftovers.RemoveLayers(machine, _log.Add);

        Assert.Empty(machine.GetSubKeyNames());
        Assert.Empty(_log);
    }

    [Fact]
    public void The_logging_switches_go_and_the_users_other_variables_stay()
    {
        using var hives = new Hives();
        hives.Set("user", "Environment", "CFX_OSD_VERBOSE_LOG", "1");
        hives.Set("user", "Environment", "CFX_HOOK_LOG", "1");
        hives.Set("user", "Environment", "Path", @"C:\Tools");
        hives.Set("user", "Environment", "CAPFRAMEX_SERVICE_PORT", "17400");

        using var user = hives.Of("user");

        Assert.True(Leftovers.RemoveLoggingVariables(user, _log.Add));
        Assert.Equal(new[] { "CAPFRAMEX_SERVICE_PORT", "Path" }, Sorted(hives.Names("user", "Environment")));
        Assert.False(Leftovers.RemoveLoggingVariables(user, _log.Add));
    }

    [Fact]
    public void The_entry_early_versions_started_with_windows_by_is_found_and_goes()
    {
        const string Run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

        using var hives = new Hives();
        hives.Set("machine", Run, "CapFrameX", @"C:\Program Files (x86)\CapFrameX\CapFrameX.exe");
        hives.Set("machine", Run, "Steam", "steam.exe");

        using var machine = hives.Of("machine");

        Assert.True(Leftovers.HasRunEntry(machine));
        Assert.True(Leftovers.RemoveRunEntry(machine, _log.Add));
        Assert.False(Leftovers.HasRunEntry(machine));
        Assert.Equal(new[] { "Steam" }, hives.Names("machine", Run));
    }

    [Fact]
    public void The_sign_in_of_1x_goes_from_its_folders_and_nothing_else_does()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "cfx-setup-" + System.Guid.NewGuid().ToString("N"))).FullName;

        try
        {
            string Folder(string name, params string[] files)
            {
                var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;

                foreach (var file in files)
                {
                    File.WriteAllText(Path.Combine(folder, file), "");
                }

                return folder;
            }

            var own = Folder("own", Leftovers.SignIn, "portable.json");
            var without = Folder("without", "CapFrameX.exe");
            var others = Folder("others", Leftovers.SignIn);

            Leftovers.RemoveSignIn([own, without, others, Path.Combine(root, "gone")], folder => folder != others, _log.Add);

            Assert.Equal([Path.Combine(own, "portable.json")], Directory.GetFiles(own));
            Assert.Single(Directory.GetFiles(without));
            Assert.Single(Directory.GetFiles(others));
            Assert.Equal(2, _log.Count);
            Assert.StartsWith("Removed '", _log[0]);
            Assert.EndsWith("stays.", _log[1]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string[] Sorted(string[] names)
    {
        System.Array.Sort(names, System.StringComparer.OrdinalIgnoreCase);

        return names;
    }
}
