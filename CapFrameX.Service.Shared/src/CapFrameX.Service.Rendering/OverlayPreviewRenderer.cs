using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Rendering;

/// <summary>
/// Draws overlay designs through CapFrameX.OSD's scene core, the renderer of the overlay itself: what
/// the preview shows is what the game will.
/// </summary>
/// <remarks>
/// The core's preview belongs to one thread, so one thread draws, a picture at a time. It exists while
/// pictures are asked for and for half a minute after the last one; with it go the fonts and the
/// surface. The design stays loaded between two pictures of it, so an editor that only changes values
/// does not pay for its pictures again.
/// </remarks>
/// <param name="libraryPath">The core's library, named by the host.</param>
/// <param name="idleTime">How long the thread waits for another picture; half a minute when left out.</param>
/// <param name="logger">Records why there is no renderer.</param>
public sealed class OverlayPreviewRenderer(
    string libraryPath,
    TimeSpan? idleTime = null,
    ILogger<OverlayPreviewRenderer>? logger = null) : IOverlayPreviewRenderer, IDisposable
{
    private readonly ILogger _logger = logger ?? NullLogger<OverlayPreviewRenderer>.Instance;
    private readonly TimeSpan _idleTime = idleTime ?? TimeSpan.FromSeconds(30);
    private readonly object _gate = new();
    private readonly Queue<Action<Canvas>> _work = new();
    private Thread? _thread;
    private bool _disposed;

    private readonly Lock _loading = new();
    private SceneCore? _core;
    private PlatformAvailability? _availability;

    /// <inheritdoc />
    public PlatformAvailability Availability
    {
        get
        {
            lock (_loading)
            {
                if (_availability is null)
                {
                    _core = SceneCore.Load(libraryPath, out var problem);
                    _availability = problem is null ? PlatformAvailability.Available : PlatformAvailability.Unavailable(problem);

                    if (problem is not null)
                    {
                        _logger.LogInformation("Overlay preview: {Problem}", problem);
                    }
                }

                return _availability;
            }
        }
    }

    /// <summary>Whether the drawing thread exists, for the tests.</summary>
    internal bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _thread is not null;
            }
        }
    }

    /// <inheritdoc />
    public Task<OverlayPreviewPicture> RenderAsync(OverlayPreviewScene scene, CancellationToken cancellationToken = default) =>
        DoAsync(scene, canvas => canvas.Render(scene), cancellationToken);

    /// <inheritdoc />
    public Task<OverlayPreviewLayout> MeasureAsync(OverlayPreviewScene scene, CancellationToken cancellationToken = default) =>
        DoAsync(scene, canvas => canvas.Measure(scene), cancellationToken);

    /// <inheritdoc />
    public void Dispose()
    {
        Thread? thread;

        lock (_gate)
        {
            _disposed = true;
            thread = _thread;
            Monitor.PulseAll(_gate);
        }

        thread?.Join(TimeSpan.FromSeconds(5));
    }

    private Task<T> DoAsync<T>(OverlayPreviewScene scene, Func<Canvas, T> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        Check(scene);

        if (Availability is { IsAvailable: false } unavailable)
        {
            throw new InvalidOperationException(unavailable.Reason);
        }

        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _work.Enqueue(canvas =>
            {
                // The caller of an editor that has moved on does not wait any more.
                if (cancellationToken.IsCancellationRequested)
                {
                    done.TrySetCanceled(cancellationToken);
                    return;
                }

                try
                {
                    done.TrySetResult(work(canvas));
                }
                catch (Exception exception)
                {
                    done.TrySetException(exception);
                }
            });

            if (_thread is null)
            {
                _thread = new Thread(Draw) { IsBackground = true, Name = "CX overlay preview" };
                _thread.Start();
            }
            else
            {
                Monitor.PulseAll(_gate);
            }
        }

        return done.Task;
    }

    private static void Check(OverlayPreviewScene scene)
    {
        if (!(scene.Zoom is >= OverlayPreviewScene.MinimumZoom and <= OverlayPreviewScene.MaximumZoom))
        {
            throw new ArgumentOutOfRangeException(nameof(scene), "The zoom is out of range.");
        }

        if (scene.Margin is < 0 or > OverlayPreviewScene.MaximumMargin)
        {
            throw new ArgumentOutOfRangeException(nameof(scene), "The margin is out of range.");
        }

        if (scene.Width is < OverlayPreviewScene.MinimumSide or > OverlayPreviewScene.MaximumSide
            || scene.Height is < OverlayPreviewScene.MinimumSide or > OverlayPreviewScene.MaximumSide
            || (scene is { Width: { } width, Height: { } height } && width * height > OverlayPreviewScene.MaximumPixels))
        {
            throw new ArgumentOutOfRangeException(nameof(scene), "The size is out of range.");
        }
    }

    private void Draw()
    {
        using var canvas = new Canvas(_core!);

        while (true)
        {
            Action<Canvas>? work;

            lock (_gate)
            {
                while (_work.Count == 0)
                {
                    // Nobody can queue anything between the decision and the end of the thread.
                    if (_disposed || !Monitor.Wait(_gate, _idleTime) && _work.Count == 0)
                    {
                        _thread = null;
                        return;
                    }
                }

                work = _work.Dequeue();
            }

            work(canvas);
        }
    }

    /// <summary>The core's preview and what is loaded into it. Belongs to the drawing thread.</summary>
    private sealed class Canvas(SceneCore core) : IDisposable
    {
        private nint _preview;
        private byte[] _pixels = [];
        private string? _loaded;
        private string? _problem;

        public OverlayPreviewPicture Render(OverlayPreviewScene scene)
        {
            var (width, height) = Place(scene);

            if (!core.SetValues(_preview, scene.ValuesJson))
            {
                throw new OverlaySceneException("The values are not ones the overlay can show.");
            }

            core.SetFrames(_preview, scene.Frames);

            // The editor asks for one size again and again.
            if (_pixels.Length != width * height * 4)
            {
                _pixels = new byte[width * height * 4];
            }

            if (!core.Render(_preview, _pixels, width))
            {
                // Without memory for its surface the core draws nothing any more: the next question gets a new one.
                Dispose();

                throw new InvalidOperationException("The overlay renderer could not draw the preview.");
            }

            return new OverlayPreviewPicture(PngEncoder.Encode(new OverlayPicture(width, height, _pixels)), Describe(width, height));
        }

        public OverlayPreviewLayout Measure(OverlayPreviewScene scene)
        {
            var (width, height) = Place(scene);

            return Describe(width, height);
        }

        public void Dispose()
        {
            if (_preview != 0)
            {
                core.Destroy(_preview);
                _preview = 0;
                _loaded = null;
            }
        }

        private OverlayPreviewLayout Describe(int width, int height) => core.Describe(_preview, width, height, _problem);

        /// <summary>Loads the design unless it is there, and sets size and zoom.</summary>
        private (int Width, int Height) Place(OverlayPreviewScene scene)
        {
            if (_preview == 0 && (_preview = core.Create()) == 0)
            {
                throw new InvalidOperationException("The overlay renderer could not be created.");
            }

            if (_loaded != scene.TemplateJson)
            {
                var template = OverlayTemplate.Read(scene.TemplateJson);

                // At its own size, so the zoom of the picture before decides nothing about this design.
                _loaded = null;
                core.SetView(_preview, 1, 0, checkerboard: false);

                if (!core.LoadDesign(_preview, template))
                {
                    throw new OverlaySceneException("The overlay's renderer does not accept the design.");
                }

                _loaded = scene.TemplateJson;
                _problem = template.Problem;
            }

            if (!core.SetView(_preview, scene.Zoom, scene.Margin, scene.Checkerboard))
            {
                throw new OverlaySceneException("The design is too large at this zoom.");
            }

            var (width, height) = Size(scene, core.PanelSize(_preview));
            core.Resize(_preview, width, height);

            return (width, height);
        }

        /// <summary>The picture's size: a side nobody asked for is what the design needs beside the other.</summary>
        private static (int Width, int Height) Size(OverlayPreviewScene scene, (int Width, int Height) panel)
        {
            var free = 2 * scene.Margin;

            var scale = Math.Min(1, Math.Min(
                (double)((scene.Width ?? OverlayPreviewScene.MaximumSide) - free) / panel.Width,
                (double)((scene.Height ?? OverlayPreviewScene.MaximumSide) - free) / panel.Height));

            scale = Math.Max(scale, 0);

            while (true)
            {
                var width = scene.Width ?? Side(panel.Width);
                var height = scene.Height ?? Side(panel.Height);

                if (width * height <= OverlayPreviewScene.MaximumPixels)
                {
                    return (width, height);
                }

                scale *= 0.98;
            }

            int Side(int own) => Math.Clamp(
                (int)Math.Ceiling(own * scale) + free,
                OverlayPreviewScene.MinimumSide,
                OverlayPreviewScene.MaximumSide);
        }
    }
}
