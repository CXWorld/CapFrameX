using System.Runtime.InteropServices;
using System.Text;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Rendering;

/// <summary>
/// CapFrameX.OSD's scene core as a library: the functions of its C interface the preview uses
/// (<c>cfx_osd_preview_*</c> of <c>osd_c_api.h</c>).
/// </summary>
internal sealed unsafe class SceneCore
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Image
    {
        public uint Width;
        public uint Height;
        public byte* Pixels;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Layout
    {
        public float Scale;
        public float X;
        public float Y;
        public float Width;
        public float Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TileBounds
    {
        public int Index;
        public float X;
        public float Y;
        public float Width;
        public float Height;
    }

    private readonly delegate* unmanaged[Cdecl]<int, int, nint> _create;
    private readonly delegate* unmanaged[Cdecl]<nint, float, int, int, int> _setView;
    private readonly delegate* unmanaged[Cdecl]<nint, int*, int*, int> _getPanelSize;
    private readonly delegate* unmanaged[Cdecl]<nint, int, int, void> _resize;
    private readonly delegate* unmanaged[Cdecl]<nint, byte*, Image*, uint, int> _loadDesign;
    private readonly delegate* unmanaged[Cdecl]<nint, byte*, int> _setMetrics;
    private readonly delegate* unmanaged[Cdecl]<nint, OverlayPreviewFrame*, int, void> _pushSamples;
    private readonly delegate* unmanaged[Cdecl]<nint, void> _resetSamples;
    private readonly delegate* unmanaged[Cdecl]<nint, double, byte*, uint, uint, int> _render;
    private readonly delegate* unmanaged[Cdecl]<nint, Layout*, TileBounds*, int, int> _getLayout;
    private readonly delegate* unmanaged[Cdecl]<nint, void> _destroy;

    private SceneCore(nint library)
    {
        _create = (delegate* unmanaged[Cdecl]<int, int, nint>)Find("create_bitmap");
        _setView = (delegate* unmanaged[Cdecl]<nint, float, int, int, int>)Find("set_view");
        _getPanelSize = (delegate* unmanaged[Cdecl]<nint, int*, int*, int>)Find("get_panel_size");
        _resize = (delegate* unmanaged[Cdecl]<nint, int, int, void>)Find("resize");
        _loadDesign = (delegate* unmanaged[Cdecl]<nint, byte*, Image*, uint, int>)Find("load_design");
        _setMetrics = (delegate* unmanaged[Cdecl]<nint, byte*, int>)Find("set_metrics_json");
        _pushSamples = (delegate* unmanaged[Cdecl]<nint, OverlayPreviewFrame*, int, void>)Find("push_samples");
        _resetSamples = (delegate* unmanaged[Cdecl]<nint, void>)Find("reset_samples");
        _render = (delegate* unmanaged[Cdecl]<nint, double, byte*, uint, uint, int>)Find("render_bitmap");
        _getLayout = (delegate* unmanaged[Cdecl]<nint, Layout*, TileBounds*, int, int>)Find("get_layout");
        _destroy = (delegate* unmanaged[Cdecl]<nint, void>)Find("destroy");

        nint Find(string function) => NativeLibrary.GetExport(library, "cfx_osd_preview_" + function);
    }

    /// <summary>Loads the library; it stays loaded.</summary>
    /// <param name="path">The file.</param>
    /// <param name="problem">Why it cannot be used, phrased for a user.</param>
    public static SceneCore? Load(string path, out string? problem)
    {
        if (!File.Exists(path))
        {
            problem = $"The overlay renderer ({Path.GetFileName(path)}) is not installed with this service.";
            return null;
        }

        nint library;

        try
        {
            library = NativeLibrary.Load(path);
        }
        catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException)
        {
            problem = $"The overlay renderer ({Path.GetFileName(path)}) cannot be loaded: {exception.Message}";
            return null;
        }

        try
        {
            problem = null;
            return new SceneCore(library);
        }
        catch (EntryPointNotFoundException)
        {
            NativeLibrary.Free(library);
            problem = $"The overlay renderer ({Path.GetFileName(path)}) is older than this service and cannot draw a preview.";
            return null;
        }
    }

    /// <summary>A preview; null when there is no memory for it.</summary>
    public nint Create() => _create(OverlayPreviewScene.MinimumSide, OverlayPreviewScene.MinimumSide);

    public void Destroy(nint preview) => _destroy(preview);

    public bool SetView(nint preview, double zoom, int margin, bool checkerboard) =>
        _setView(preview, (float)zoom, margin, checkerboard ? 0 : 1) != 0;

    public (int Width, int Height) PanelSize(nint preview)
    {
        int width, height;

        return _getPanelSize(preview, &width, &height) != 0 ? (width, height) : (0, 0);
    }

    public void Resize(nint preview, int width, int height) => _resize(preview, width, height);

    public bool LoadDesign(nint preview, OverlayTemplate template)
    {
        var images = stackalloc Image[Math.Max(1, template.Pictures.Count)];
        var pinned = new GCHandle[template.Pictures.Count];

        try
        {
            for (var index = 0; index < pinned.Length; index++)
            {
                var picture = template.Pictures[index];

                pinned[index] = GCHandle.Alloc(picture.Pixels, GCHandleType.Pinned);
                images[index] = new Image
                {
                    Width = (uint)picture.Width,
                    Height = (uint)picture.Height,
                    Pixels = (byte*)pinned[index].AddrOfPinnedObject(),
                };
            }

            fixed (byte* json = Terminated(template.Json))
            {
                return _loadDesign(preview, json, images, (uint)pinned.Length) != 0;
            }
        }
        finally
        {
            foreach (var handle in pinned)
            {
                if (handle.IsAllocated)
                {
                    handle.Free();
                }
            }
        }
    }

    public bool SetValues(nint preview, string valuesJson)
    {
        fixed (byte* json = Terminated(Encoding.UTF8.GetBytes(valuesJson)))
        {
            return _setMetrics(preview, json) != 0;
        }
    }

    public void SetFrames(nint preview, IReadOnlyList<OverlayPreviewFrame> frames)
    {
        _resetSamples(preview);

        // The record has the members of cfx_osd_stream_sample in its order.
        fixed (OverlayPreviewFrame* samples = frames as OverlayPreviewFrame[] ?? [.. frames])
        {
            _pushSamples(preview, samples, frames.Count);
        }
    }

    public bool Render(nint preview, byte[] pixels, int width)
    {
        fixed (byte* target = pixels)
        {
            return _render(preview, 0, target, (uint)pixels.Length, (uint)width * 4) != 0;
        }
    }

    public OverlayPreviewLayout Describe(nint preview, int width, int height, string? problem)
    {
        Layout layout;
        var count = _getLayout(preview, &layout, null, 0);
        var bounds = new TileBounds[Math.Max(0, count)];

        fixed (TileBounds* tiles = bounds)
        {
            _getLayout(preview, &layout, tiles, bounds.Length);
        }

        return new OverlayPreviewLayout(
            width,
            height,
            Math.Round(layout.Scale, 4),
            Bounds(layout.X, layout.Y, layout.Width, layout.Height),
            [.. bounds.Select(tile => Bounds(tile.X, tile.Y, tile.Width, tile.Height))],
            problem);

        static OverlayPreviewBounds Bounds(float x, float y, float width, float height) =>
            new(Math.Round(x, 2), Math.Round(y, 2), Math.Round(width, 2), Math.Round(height, 2));
    }

    private static byte[] Terminated(byte[] text)
    {
        var terminated = new byte[text.Length + 1];
        text.CopyTo(terminated, 0);

        return terminated;
    }
}
