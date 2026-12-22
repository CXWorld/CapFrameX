#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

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
internal sealed class FrameRowFeed : IDisposable
{
    /// <summary>Where a row names the process.</summary>
    public const int ProcessColumn = 0;

    /// <summary>Where it names the runtime.</summary>
    public const int RuntimeColumn = 1;

    private readonly IFrameSource _source;
    private readonly Func<int, bool> _throughLayer;
    private readonly ILogger _logger;
    private readonly Subject<string[]> _rows = new();
    private CancellationTokenSource? _ending;
    private Task _reading = Task.CompletedTask;
    private int _processId;
    private volatile bool _ask;

    /// <summary>Creates the feed; it reads nothing yet.</summary>
    /// <param name="source">The frames.</param>
    /// <param name="throughLayer">Whether CapFrameX's Vulkan layer sees the pictures of a process now.</param>
    /// <param name="logger">Records a source that fails.</param>
    public FrameRowFeed(IFrameSource source, Func<int, bool> throughLayer, ILogger logger) =>
        (_source, _throughLayer, _logger) = (source, throughLayer, logger);

    /// <summary>The rows, on the thread that reads the source.</summary>
    public IObservable<string[]> Rows => _rows;

    /// <summary>Reads the frames of a process from now on; of none with 0. Asked again it starts over where the source has ended.</summary>
    public void Follow(int processId)
    {
        _ask = true;

        if (processId == _processId && (processId == 0 || !_reading.IsCompleted))
        {
            return;
        }

        _ending?.Cancel();
        _ending = null;
        _processId = processId;

        if (processId != 0)
        {
            var ending = _ending = new CancellationTokenSource();

            // Not on this thread: the first subscription starts PresentMon.
            _reading = Task.Run(() => ReadAsync(processId, ending.Token));
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Follow(0);
        _rows.OnCompleted();
    }

    private async Task ReadAsync(int processId, CancellationToken ending)
    {
        try
        {
            var rows = new Dictionary<string, string[]>(StringComparer.Ordinal);
            var process = processId.ToString(CultureInfo.InvariantCulture);
            var throughLayer = false;

            await using var subscription = await _source.SubscribeAsync(processId, ending);

            await foreach (var frame in subscription.Frames.WithCancellation(ending))
            {
                if (frame.Runtime is not { Length: > 0 } runtime)
                {
                    continue;
                }

                if (!HookOverlayManager.IsDxgiRuntime(runtime))
                {
                    if (_ask)
                    {
                        _ask = false;
                        throughLayer = _throughLayer(processId);
                    }

                    runtime = throughLayer ? VulkanLayerWords.Runtime : runtime;
                }

                if (!rows.TryGetValue(runtime, out var row))
                {
                    rows.Add(runtime, row = [process, runtime]);
                }

                _rows.OnNext(row);
            }
        }
        catch (OperationCanceledException)
        {
            // Another target, or none.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Overlay: the frames of process {ProcessId} cannot be read.", processId);
        }
    }
}
