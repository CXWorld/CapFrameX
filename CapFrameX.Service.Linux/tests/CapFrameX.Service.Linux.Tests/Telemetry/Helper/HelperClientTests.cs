using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Telemetry.Sensors;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Linux.Tests.Telemetry.Helper;

/// <summary>
/// The service's connection to the telemetry helper: when it connects and closes, what it makes of
/// the values the helper sends, and how it survives a helper that is not there, was restarted or
/// sends nonsense.
/// </summary>
public sealed class HelperClientTests
{
    private const string SocketPath = "/run/capframex-telemetry-helper/1000/helper.sock";

    private static readonly HelperValueKey PackagePower = HelperValueKey.Rapl(0, "energy-pkg");
    private static readonly HelperValueKey CoresPower = HelperValueKey.Rapl(0, "energy-cores");
    private static readonly HelperValueKey Render = HelperValueKey.Gpu(HelperValueSource.I915, "0000:00:02.0", "rcs0-busy");
    private static readonly HelperValueKey Frequency = HelperValueKey.Gpu(HelperValueSource.I915, "0000:00:02.0", "actual-frequency");
    private static readonly HelperValueKey Voltage = new(HelperValueSource.Register, string.Empty, 0, -1, "core-voltage");
    private static readonly HelperValueKey Prochot = new(HelperValueSource.Register, string.Empty, 0, -1, "limit-prochot");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryLinuxFileSystem _files = new();
    private readonly FakeHelperTransport _helper = new();

    public HelperClientTests()
    {
        _helper.Offer(HelperValueKind.Power, PackagePower);
        _helper.Offer(HelperValueKind.Power, CoresPower);
        _helper.Offer(HelperValueKind.Share, Render);
        _helper.Offer(HelperValueKind.Frequency, Frequency);
        _helper.Offer(HelperValueKind.Voltage, Voltage, 1000);
        _helper.Offer(HelperValueKind.Flag, Prochot, 1000);
    }

    [Fact]
    public void Nothing_connects_before_a_value_is_read()
    {
        using var client = Client();

        Assert.True(client.IsInstalled);
        Assert.Equal(HelperState.Installed, client.State);
        Assert.Null(client.Problem);
        Assert.Empty(_helper.Connections);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public void The_first_read_says_hello_takes_the_catalogue_and_subscribes_to_the_value()
    {
        using var client = Client();

        Assert.Null(Read(client, PackagePower));

        var connection = _helper.Current;

        Assert.Equal(HelperMessages.Hello(), connection.Sent[0]);
        Assert.Equal(250u, connection.Subscription.IntervalMs);
        Assert.Equal(new uint[] { 0 }, connection.Subscription.Ids);
        Assert.Equal(HelperState.Answering, client.State);
        Assert.Equal(HelperProtocol.AccessPerf, client.Access);
    }

    [Fact]
    public void Readings_are_handed_out_in_the_units_of_the_catalogue()
    {
        using var client = Client();

        foreach (var key in new[] { PackagePower, Render, Frequency, Voltage, Prochot })
        {
            Assert.Null(Read(client, key));
        }

        Assert.Equal(new uint[] { 0, 2, 3, 4, 5 }, _helper.Current.Subscription.Ids);

        // The first message of a subscription has nothing to average yet.
        _helper.Current.Push(FakeHelperTransport.Values(250, 0, (0, HelperReadingStatus.Pending, 0), (2, HelperReadingStatus.Pending, 0)));
        _helper.Current.Push(FakeHelperTransport.Values(
            250,
            250_000_000,
            (0, HelperReadingStatus.Ok, 1852),
            (2, HelperReadingStatus.Ok, 731),
            (3, HelperReadingStatus.Ok, 1349),
            (4, HelperReadingStatus.Ok, 1024),
            (5, HelperReadingStatus.Ok, 1)));

        var pass = Pass();

        Assert.Equal(18.52, client.Read(pass, PackagePower));
        Assert.Equal(73.1, client.Read(pass, Render));
        Assert.Equal(1349, client.Read(pass, Frequency));
        Assert.Equal(1.024, client.Read(pass, Voltage));
        Assert.Equal(1, client.Read(pass, Prochot));
    }

    [Fact]
    public void Several_messages_since_the_previous_read_are_averaged_by_the_time_they_cover()
    {
        using var client = Client();
        Read(client, PackagePower);
        Read(client, Prochot);

        _helper.Current.Push(FakeHelperTransport.Values(100, 100_000_000, (0, HelperReadingStatus.Ok, 1000), (5, HelperReadingStatus.Ok, 0)));
        _helper.Current.Push(FakeHelperTransport.Values(100, 300_000_000, (0, HelperReadingStatus.Ok, 2000), (5, HelperReadingStatus.Ok, 1)));
        _helper.Current.Push(FakeHelperTransport.Values(100, 100_000_000, (0, HelperReadingStatus.Pending, 0), (5, HelperReadingStatus.Ok, 0)));

        var pass = Pass();

        // (10 W x 0.1 s + 20 W x 0.3 s) / 0.4 s; a limit that held for one of the intervals held.
        Assert.Equal(17.5, client.Read(pass, PackagePower));
        Assert.Equal(1, client.Read(pass, Prochot));
    }

    [Fact]
    public void A_read_faster_than_the_helper_gets_the_last_value_again_but_not_forever()
    {
        using var client = Client();
        Read(client, PackagePower);
        _helper.Current.Push(FakeHelperTransport.Values(250, 250_000_000, (0, HelperReadingStatus.Ok, 1852)));

        Assert.Equal(18.52, Read(client, PackagePower));

        _time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(18.52, Read(client, PackagePower));

        // A helper that stopped sending: the value does not stand for longer than a few intervals.
        ReadEvery(client, TimeSpan.FromMilliseconds(400), 5, PackagePower);
        Assert.Equal(18.52, Read(client, PackagePower));
        ReadEvery(client, TimeSpan.FromMilliseconds(400), 1, PackagePower);
        Assert.Null(Read(client, PackagePower));
        Assert.Single(_helper.Connections);
    }

    [Fact]
    public void A_value_the_helper_samples_once_a_second_stands_between_its_messages()
    {
        using var client = Client();
        Read(client, Voltage);

        // Asked for every 250 ms, granted every second: registers are not read more often.
        _helper.Current.Push(FakeHelperTransport.Values(1000, 1_000_000_000, (4, HelperReadingStatus.Ok, 1024)));
        Assert.Equal(1.024, Read(client, Voltage));

        ReadEvery(client, TimeSpan.FromMilliseconds(250), 8, Voltage);
        Assert.Equal(1.024, Read(client, Voltage));
    }

    [Fact]
    public void The_interval_follows_the_time_between_the_reads()
    {
        using var client = Client();

        ReadEvery(client, TimeSpan.FromSeconds(1), 5, PackagePower);
        Assert.Equal(1000u, _helper.Current.Subscription.IntervalMs);

        ReadEvery(client, TimeSpan.FromMilliseconds(30), 6, PackagePower);
        Assert.Equal(100u, _helper.Current.Subscription.IntervalMs);
    }

    [Fact]
    public void A_slow_reader_is_subscribed_at_two_seconds_and_keeps_its_connection_once_its_pace_is_known()
    {
        using var client = Client();

        ReadEvery(client, TimeSpan.FromSeconds(10), 4, PackagePower);

        // Before the second read nothing says that reads are 10 s apart: the first connection closes
        // after the shortest grace period, the second stays.
        Assert.Equal((uint)HelperClient.MaximumIntervalMs, _helper.Current.Subscription.IntervalMs);
        Assert.Equal(2, _helper.Connections.Count);
        Assert.True(client.IsConnected);
        Assert.Equal(TimeSpan.FromSeconds(20), client.GracePeriod);
    }

    [Fact]
    public void A_value_that_is_no_longer_read_leaves_the_subscription()
    {
        using var client = Client();
        var pass = Pass();
        client.Read(pass, PackagePower);
        client.Read(pass, CoresPower);

        Assert.Equal(new uint[] { 0, 1 }, _helper.Current.Subscription.Ids);

        ReadEvery(client, TimeSpan.FromMilliseconds(250), 16, PackagePower);

        Assert.Equal(new uint[] { 0 }, _helper.Current.Subscription.Ids);
    }

    [Fact]
    public void Without_reads_the_connection_is_closed_after_the_grace_period()
    {
        using var client = Client();
        Read(client, PackagePower);

        _time.Advance(HelperClient.MinimumGracePeriod - HelperClient.IdleCheck);
        Assert.True(client.IsConnected);

        // The client's own timer: the sensor hub stops reading, it does not say goodbye.
        _time.Advance(HelperClient.IdleCheck);
        Assert.False(client.IsConnected);
        Assert.True(_helper.Current.Disposed);

        // The next read connects again.
        Read(client, PackagePower);
        Assert.Equal(2, _helper.Connections.Count);
    }

    [Fact]
    public void A_helper_that_is_not_installed_costs_a_stat_call_and_the_values_read_nothing()
    {
        _helper.Installed = false;
        using var client = Client();

        Assert.Null(Read(client, PackagePower));
        Assert.Equal(HelperState.NotInstalled, client.State);
        Assert.Equal(
            "CPU package power needs the telemetry helper (capframex-telemetry-helper), which is not installed",
            HelperTexts.Needs("CPU package power", client));

        var asked = _helper.ExistsCalls;
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.Null(Read(client, PackagePower));
        Assert.Equal(asked, _helper.ExistsCalls);

        // Installed meanwhile: the next attempt after the wait finds it.
        _helper.Installed = true;
        _time.Advance(HelperClient.RetryAfterFailure);
        Read(client, PackagePower);
        Assert.Equal(HelperState.Answering, client.State);
    }

    [Fact]
    public void A_refused_connection_is_a_failure_with_what_the_socket_said()
    {
        _helper.Refusal = new HelperUnreachableException($"nothing listens on its socket {SocketPath}: its socket unit is stopped", installed: true);
        using var client = Client();

        Assert.Null(Read(client, PackagePower));
        Assert.Equal(HelperState.Failed, client.State);
        Assert.Equal(
            $"CPU package power needs the telemetry helper (capframex-telemetry-helper), which did not answer: nothing listens on its socket {SocketPath}: its socket unit is stopped",
            HelperTexts.Needs("CPU package power", client));
    }

    [Fact]
    public void A_helper_that_does_not_send_its_catalogue_is_given_up_on()
    {
        _helper.Answers = false;
        using var client = Client();

        Assert.Null(Read(client, PackagePower));
        Assert.Equal(HelperState.Failed, client.State);
        Assert.Equal("it did not send its catalogue within 2 s", client.Problem);
        Assert.True(_helper.Current.Disposed);
    }

    [Fact]
    public void A_helper_of_another_protocol_version_is_not_spoken_to()
    {
        _helper.OtherVersion = true;
        using var client = Client();

        Assert.Null(Read(client, PackagePower));
        Assert.Equal(HelperState.Failed, client.State);
        Assert.Contains("another protocol version", client.Problem);
        Assert.True(_helper.Current.Disposed);
    }

    [Theory]
    [InlineData("a catalogue where values belong")]
    [InlineData("values under the type of another message")]
    [InlineData("a message shorter than its header")]
    [InlineData("a header that lies about its size")]
    [InlineData("readings that do not fit their count")]
    public void Nonsense_ends_the_connection_and_counts_as_a_failure(string nonsense)
    {
        using var client = Client();
        Read(client, PackagePower);

        _helper.Current.Push(nonsense switch
        {
            "a catalogue where values belong" => [.. _helper.CatalogMessages().First()],
            "values under the type of another message" => FakeHelperTransport.Message(HelperMessageType.Catalog, FakeHelperTransport.Values(250, 250_000_000, (0, HelperReadingStatus.Ok, 1852))[HelperProtocol.Header.Size..]),
            "a message shorter than its header" => [0x82, 0, 0],
            "a header that lies about its size" => FakeHelperTransport.Message(HelperMessageType.Values, new byte[40])[..20],
            _ => CountBeyondTheReadings(),
        });

        Assert.Null(Read(client, PackagePower));
        Assert.Equal(HelperState.Failed, client.State);
        Assert.StartsWith("it answered with something this version does not understand", client.Problem);
        Assert.True(_helper.Current.Disposed);

        // Not asked again at once.
        Read(client, PackagePower);
        Assert.Single(_helper.Connections);
    }

    [Fact]
    public void A_restarted_helper_is_connected_to_again_at_once_with_the_same_values()
    {
        using var client = Client();
        var pass = Pass();
        client.Read(pass, PackagePower);
        client.Read(pass, Render);

        _helper.Current.CloseFromHelper();

        Assert.Null(Read(client, PackagePower));
        Assert.Equal(HelperState.Installed, client.State);

        Read(client, PackagePower);

        Assert.Equal(2, _helper.Connections.Count);
        Assert.Equal(new uint[] { 0, 2 }, _helper.Current.Subscription.Ids);
        Assert.Equal(HelperState.Answering, client.State);
    }

    [Fact]
    public void A_helper_that_goes_away_twice_in_a_row_is_a_failure()
    {
        using var client = Client();
        Read(client, PackagePower);
        _helper.Current.CloseFromHelper();
        Read(client, PackagePower);
        Read(client, PackagePower);
        _helper.Current.CloseFromHelper();

        Assert.Null(Read(client, PackagePower));
        Assert.Equal(HelperState.Failed, client.State);
        Assert.Equal("the helper closed the connection", client.Problem);
    }

    [Fact]
    public void A_value_the_helper_cannot_read_has_none()
    {
        using var client = Client();
        Read(client, PackagePower);
        _helper.Current.Push(FakeHelperTransport.Values(250, 250_000_000, (0, HelperReadingStatus.Unavailable, 0)));

        Assert.Null(Read(client, PackagePower));
        Assert.Equal(HelperState.Answering, client.State);
    }

    [Fact]
    public void A_value_the_catalogue_lacks_is_not_asked_for()
    {
        using var client = Client();

        Assert.Null(Read(client, HelperValueKey.Rapl(0, "energy-ram")));
        Assert.Empty(_helper.Current.Subscriptions);
    }

    [Fact]
    public void A_catalogue_in_several_parts_is_read_whole()
    {
        for (var i = 0; i < 70; i++)
        {
            _helper.Offer(HelperValueKind.Voltage, new HelperValueKey(HelperValueSource.Register, string.Empty, 0, i, "core-vid"), 1000);
        }

        using var client = Client();

        Read(client, new HelperValueKey(HelperValueSource.Register, string.Empty, 0, 69, "core-vid"));

        Assert.Equal(new uint[] { 75 }, _helper.Current.Subscription.Ids);
    }

    [Fact]
    public void Disposing_closes_the_connection()
    {
        var client = Client();
        Read(client, PackagePower);

        client.Dispose();

        Assert.True(_helper.Current.Disposed);
    }

    private static byte[] CountBeyondTheReadings()
    {
        var message = FakeHelperTransport.Values(250, 250_000_000, (0, HelperReadingStatus.Ok, 1852));

        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(HelperProtocol.Header.Size + HelperProtocol.Values.Count.Offset), 2);

        return message;
    }

    private HelperClient Client() => new(SocketPath, _helper, _time);

    private ReadPass Pass() => new(_files, _time);

    private double? Read(HelperClient client, HelperValueKey key) => client.Read(Pass(), key);

    private void ReadEvery(HelperClient client, TimeSpan interval, int times, HelperValueKey key)
    {
        for (var i = 0; i < times; i++)
        {
            _time.Advance(interval);
            Read(client, key);
        }
    }
}
