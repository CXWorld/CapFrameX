using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>
/// What a game upscales and generates frames with, from the memory in which the Vulkan layer tells it. The game is one that cannot
/// exist, so nothing else reads or writes there. How the blocks are read has tests of its own in 1.9.
/// </summary>
public sealed class GameTechnologyTests : IDisposable
{
    private const int Active = 2;
    private const int Off = 1;
    private const int Dlss = 1;
    private const int Fsr = 3;

    // Not a process id Windows gives: those are multiples of four.
    private static int _lastGame = 1_700_000_001;

    private readonly int _game = Interlocked.Add(ref _lastGame, 4);
    private readonly List<IDisposable> _memory = [];
    private readonly GameTechnology _technology = new();

    private static ulong Now => HookStatusProbe.CurrentTickCount;

    public void Dispose() => _memory.ForEach(memory => memory.Dispose());

    private string? this[string key] => _technology.Read(_game, key);

    [Fact]
    public void Without_anything_in_the_game_nothing_is_known()
    {
        Assert.All(OverlayGameKeys.All, key => Assert.Null(this[key]));
        Assert.All(OverlayGameKeys.All, key => Assert.Null(_technology.Read(0, key)));
        Assert.Null(this["fps"]);
        Assert.Equal(OverlayGameKeys.All, GameTechnology.Keys);
    }

    [Fact]
    public void What_the_game_runs_is_named_and_what_it_ran_before_is_not()
    {
        var uses = Share(HookUpscalerUseProbe.MappingName(_game, ETelemetryHost.VulkanLayer), HookUpscalerUseProbe.Magic, HookUpscalerUseProbe.Size);
        var state = Share(FrameGenerationStateProbe.MappingName(_game), FrameGenerationStateProbe.Magic, FrameGenerationStateProbe.Size);

        Tell(state, Dlss, Active);
        Upscales(uses, Now);

        Assert.Equal("DLSS 310.7.130", this[OverlayGameKeys.UpscalerVersion]);
        Assert.Equal(("DLSS-FG", "On"), (this[OverlayGameKeys.FrameGenerationTechnology], this[OverlayGameKeys.FrameGenerationStatus]));

        // Its library is not in this game, so there is no version to name.
        Assert.Null(this[OverlayGameKeys.FrameGenerationVersion]);

        Tell(state, Dlss, Off);
        Upscales(uses, Now - 4000);
        Assert.Null(this[OverlayGameKeys.UpscalerVersion]);
        Assert.Equal("Off", this[OverlayGameKeys.FrameGenerationStatus]);

        // A game that shows no picture says nothing.
        Tell(state, Dlss, Active, Now - 4000);
        Assert.Null(this[OverlayGameKeys.FrameGenerationStatus]);
        Assert.Null(this[OverlayGameKeys.FrameGenerationTechnology]);
    }

    /// <summary>Counted from one refresh to the next, so the first ones know nothing.</summary>
    [Fact]
    public void The_factor_is_measured()
    {
        var state = Share(FrameGenerationStateProbe.MappingName(_game), FrameGenerationStateProbe.Magic, FrameGenerationStateProbe.Size);
        var counts = Share(HookFrameCountsProbe.MappingName(_game, ETelemetryHost.VulkanLayer), HookFrameCountsProbe.Magic, HookFrameCountsProbe.Size);
        var end = Now;
        var read = new List<string?>();

        Tell(state, Fsr, Active);

        // 60 rendered frames in a second, and 180 on the display.
        foreach (var ago in (ulong[])[3000, 2000, 0])
        {
            var rendered = 600 - (ago * 60 / 1000);

            counts.Write(HookFrameCountsProbe.TickOffset, end - ago);
            counts.Write(HookFrameCountsProbe.CountsOffset, rendered * 3);
            counts.Write(HookFrameCountsProbe.CountsOffset + (3 * sizeof(ulong)), rendered);
            read.Add(this[OverlayGameKeys.FrameGenerationFactor]);
        }

        Assert.Equal([null, null, "3x"], read);

        Tell(state, Fsr, Off);
        Assert.Null(this[OverlayGameKeys.FrameGenerationFactor]);
    }

    private static void Upscales(MemoryMappedViewAccessor uses, ulong at)
    {
        uses.Write(HookUpscalerUseProbe.RuntimesOffset, at);

        foreach (var (part, number) in ((ushort[])[310, 7, 130, 0]).Index())
        {
            uses.Write(HookUpscalerUseProbe.RuntimesOffset + HookUpscalerUseProbe.VersionOffset + (part * sizeof(ushort)), number);
        }
    }

    private static void Tell(MemoryMappedViewAccessor state, int technology, int activity, ulong? at = null)
    {
        state.Write(FrameGenerationStateProbe.HeartbeatOffset, at ?? Now);
        state.Write(FrameGenerationStateProbe.TechnologyOffset, technology);
        state.Write(FrameGenerationStateProbe.ActivityOffset, activity);
    }

    private MemoryMappedViewAccessor Share(string name, int magic, int size)
    {
        var header = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(header, magic);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), _game);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), size);

        var mapping = MemoryMappedFile.CreateNew(name, size);
        var view = mapping.CreateViewAccessor(0, size);
        _memory.AddRange([view, mapping]);
        view.WriteArray(0, header, 0, header.Length);

        return view;
    }
}
