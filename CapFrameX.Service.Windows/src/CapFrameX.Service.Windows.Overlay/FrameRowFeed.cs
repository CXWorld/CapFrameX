#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reactive.Subjects;
using System.Threading;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// The frames of the target as the rows 1.9's manager takes: whose picture it was, and through which runtime it was shown. The
/// manager needs them to know what to bring into the game, and that the game shows pictures at all.
/// </summary>
/// <remarks>
/// A row carries nothing of the single frame, so there is one per runtime, and nothing is allocated for a frame. PresentMon
/// calls a Vulkan game "Other" where its driver shows the pictures without DXGI; where CapFrameX's layer is the one that
/// sees them, the row says "Vulkan", which the manager knows how to judge.
/// </remarks>
internal sealed class FrameRowFeed
{
    /// <summary>Where a row names the process.</summary>
    public const int ProcessColumn = 0;

    /// <summary>Where it names the runtime.</summary>
    public const int RuntimeColumn = 1;

    private readonly Func<int, bool> _throughLayer;
    private readonly Subject<string[]> _rows = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string[]> _rowOf = new(StringComparer.Ordinal);
    private int _processId;
    private bool _ask;
    private bool _seesPictures;

    /// <summary>Creates the feed; no process is followed yet.</summary>
    /// <param name="throughLayer">Whether CapFrameX's Vulkan layer sees the pictures of a process now.</param>
    public FrameRowFeed(Func<int, bool> throughLayer) => _throughLayer = throughLayer;

    /// <summary>The rows, on the thread the frames come on.</summary>
    public IObservable<string[]> Rows => _rows;

    /// <summary>
    /// Takes the frames of a process from now on; of none with 0. Said again, the layer is asked again with the next frame it
    /// may have to do with.
    /// </summary>
    public void Follow(int processId)
    {
        lock (_gate)
        {
            _ask = true;

            if (processId != _processId)
            {
                _processId = processId;
                _rowOf.Clear();
            }
        }
    }

    /// <summary>Takes a frame, of whichever process.</summary>
    public void Add(in FrameSample frame)
    {
        if (frame.Runtime is not { Length: > 0 } runtime)
        {
            return;
        }

        string[]? row;

        lock (_gate)
        {
            if (_processId == 0 || frame.ProcessId != _processId)
            {
                return;
            }

            if (!HookOverlayManager.IsDxgiRuntime(runtime))
            {
                if (_ask)
                {
                    _ask = false;
                    _seesPictures = _throughLayer(_processId);
                }

                runtime = _seesPictures ? VulkanLayerWords.Runtime : runtime;
            }

            if (!_rowOf.TryGetValue(runtime, out row))
            {
                _rowOf.Add(runtime, row = [_processId.ToString(CultureInfo.InvariantCulture), runtime]);
            }
        }

        _rows.OnNext(row);
    }

    /// <summary>No row comes any more, whatever frame still does.</summary>
    public void Complete() => _rows.OnCompleted();
}
