using System.IO.MemoryMappedFiles;
using System.Text;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>
/// The channels as the hook and the layer read them, by names of a test's own. The layouts are those of the native readers
/// (<c>overlay_design_channel.h</c>, <c>overlay_metrics_shm.cpp</c>, <c>overlay_placement_shm.cpp</c>, <c>overlay.cpp</c>).
/// </summary>
internal sealed class PublishedOverlay
{
    private const int Payload = 1024 * 1024;

    /// <summary>
    /// Names nobody else has. The live ones exist once per PC: a test that opened them would write into the overlay of a
    /// CapFrameX that runs beside it.
    /// </summary>
    public OverlayChannelNames Names { get; } = Own(Guid.NewGuid().ToString("N"));

    public (int Target, bool Enabled, string Template, string Values, ulong TemplateRevision, ulong ValuesRevision, long WrittenAt)? Design =>
        Read<(int, bool, string, string, ulong, ulong, long)>(Names.Design, view =>
        {
            Assert.Equal(0x31445843u, view.ReadUInt32(0));
            Assert.Equal(1u, view.ReadUInt32(4));
            Assert.Equal(0u, view.ReadUInt32(8) & 1); // even: nobody is writing

            return (
                view.ReadInt32(12),
                view.ReadInt32(16) == 1,
                Text(view, 64, view.ReadInt32(20)),
                Text(view, 64 + Payload, view.ReadInt32(24)),
                view.ReadUInt64(40),
                view.ReadUInt64(48),
                view.ReadInt64(32));
        });

    public (int Target, int Rows, uint Flags)? Metrics => Read<(int, int, uint)>(Names.Metrics, view =>
    {
        Assert.Equal(0x31584643u, view.ReadUInt32(0));
        Assert.Equal(5u, view.ReadUInt32(4));
        Assert.Equal(0u, view.ReadUInt32(8) & 1);

        return (view.ReadInt32(16), view.ReadInt32(12), view.ReadUInt32(20));
    });

    public (int Anchor, int X, int Y, uint Sequence)? Placement => Read<(int, int, int, uint)>(Names.Placement, view =>
        (view.ReadInt32(12), view.ReadInt32(16), view.ReadInt32(20), view.ReadUInt32(8)));

    /// <summary>What the hook goes by: the shared memory beside the event, and the event itself, which older hooks ask.</summary>
    public bool? Visible
    {
        get
        {
            var state = Read<bool>(Names.Visibility + "_State", view => view.ReadInt32(8) != 0);

            if (state is null || !EventWaitHandle.TryOpenExisting(Names.Visibility, out var @event))
            {
                return null;
            }

            using (@event)
            {
                Assert.Equal(state, @event.WaitOne(0));
            }

            return state;
        }
    }

    public bool AnythingExists => Design is not null || Metrics is not null || Placement is not null || Visible is not null;

    private static OverlayChannelNames Own(string id) => new(
        $@"Local\CfxOverlayTest_{id}_Design", $@"Local\CfxOverlayTest_{id}_Metrics", $@"Local\CfxOverlayTest_{id}_Placement", $@"Local\CfxOverlayTest_{id}_Visible");

    private static string Text(MemoryMappedViewAccessor view, long offset, int length)
    {
        var bytes = new byte[length];
        view.ReadArray(offset, bytes, 0, length);

        return Encoding.UTF8.GetString(bytes);
    }

    private static T? Read<T>(string name, Func<MemoryMappedViewAccessor, T> read)
        where T : struct
    {
        try
        {
            using var file = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
            using var view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            return read(view);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
