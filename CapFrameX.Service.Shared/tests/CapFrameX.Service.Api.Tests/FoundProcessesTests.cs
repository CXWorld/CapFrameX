using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// A client chooses among the processes the service found, and names none itself (Windows service plan 4, rule 5): the hook goes into the one that is
/// chosen.
/// </summary>
public sealed class FoundProcessesTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Neither_the_capture_nor_the_overlay_goes_into_a_process_that_was_only_named()
    {
        var overlay = new Targets();
        var factory = new CaptureApiFactory { Overlay = true, OverlayBackend = overlay };
        await factory.InitializeAsync();

        try
        {
            factory.Source.Processes.Add(new PresentingProcess(4242, "Game"));
            using var client = factory.CreateCaller();
            (await client.PostAsJsonAsync("/api/overlay/active", new { profileId = "Capture-Session" }, Json)).EnsureSuccessStatusCode();
            await UntilAsync(async () => (await client.GetFromJsonAsync<JsonElement>("/api/capture/processes")).GetProperty("processes").GetArrayLength() == 1);

            // This test itself, the system's, none, and what is no number of a process.
            foreach (var named in new[] { Environment.ProcessId, 4, 0, -1, int.MaxValue, 4243 })
            {
                var refused = await client.PutAsJsonAsync("/api/capture/target", new { processId = named }, Json);

                Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
                Assert.False(factory.Source.IsSubscribed(named));
                Assert.DoesNotContain(named, overlay.Asked);
            }

            // No other field takes one.
            foreach (var body in new object[] { new { processId = "4243" }, new { processId = (int?)null }, new { pid = 4243 }, new { processId = 4242.5 }, new { name = "explorer.exe" } })
            {
                Assert.InRange((int)(await client.PutAsJsonAsync("/api/capture/target", body, Json)).StatusCode, 400, 499);
            }

            (await client.PostAsJsonAsync("/api/overlay/active", new { profileId = "Capture-Session", targetProcessId = 4243, processId = 4243, visible = true }, Json)).EnsureSuccessStatusCode();
            Assert.DoesNotContain(4243, overlay.Asked);

            // The one that was found is taken.
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/capture/target", new { processId = 4242 }, Json)).StatusCode);
            await UntilAsync(() => Task.FromResult(overlay.Asked.Contains(4242)));
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    private static async Task UntilAsync(Func<Task<bool>> there)
    {
        for (var waited = 0; !await there(); waited += 20)
        {
            Assert.True(waited < 10_000, "it did not come");
            await Task.Delay(20);
        }
    }

    /// <summary>An overlay that writes down which process it was sent to.</summary>
    private sealed class Targets : IOverlayBackend
    {
        private readonly List<int> _asked = [];

        public event Action? StateChanged
        {
            add { }
            remove { }
        }

        public int[] Asked
        {
            get
            {
                lock (_asked)
                {
                    return [.. _asked];
                }
            }
        }

        public IReadOnlyList<OverlayWay> Ways => [OverlayWay.InGame];

        public IReadOnlyList<OverlayDisplay> Displays => [];

        public PlatformAvailability Availability => PlatformAvailability.Available;

        public OverlayBackendState State => new(OverlayDelivery.Waiting);

        public ValueTask ApplyAsync(string? templateJson, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SetTargetAsync(int? processId, CancellationToken cancellationToken = default)
        {
            lock (_asked)
            {
                if (processId is { } asked)
                {
                    _asked.Add(asked);
                }
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SetOptionsAsync(OverlayOptions options, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask PublishValuesAsync(string valuesJson, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
