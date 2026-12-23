using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Shared.Tests.Overlay;

namespace CapFrameX.Service.Shared.Tests.Platform;

/// <summary>One service per runtime directory, whatever program it is.</summary>
public sealed class ServiceInstanceTests : IDisposable
{
    private static readonly TimeSpan NoPatience = TimeSpan.Zero;

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_second_service_of_a_directory_gets_no_claim_and_changes_nothing()
    {
        using var first = ServiceInstance.Claim(_folder);
        Assert.NotNull(first);
        ServiceEndpointFile.Publish(_folder, 17337);
        var before = Snapshot();

        Assert.Null(ServiceInstance.Claim(_folder, NoPatience));

        Assert.Equal("another CapFrameX service is running and answers at http://127.0.0.1:17337.", ServiceInstance.DescribeRunning(_folder));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void A_service_with_another_directory_runs_beside_it()
    {
        using var other = new TemporaryFolder();
        using var first = ServiceInstance.Claim(_folder);
        using var portable = ServiceInstance.Claim(other, NoPatience);

        Assert.NotNull(portable);
    }

    [Fact]
    public void The_directory_is_free_again_when_the_service_has_ended()
    {
        ServiceInstance.Claim(_folder)!.Dispose();

        using var next = ServiceInstance.Claim(_folder, NoPatience);

        Assert.NotNull(next);
    }

    [Fact]
    public async Task A_start_waits_for_one_that_is_just_ending()
    {
        var ending = ServiceInstance.Claim(_folder)!;
        var start = Task.Run(() => ServiceInstance.Claim(_folder, TimeSpan.FromSeconds(10)));

        await Task.Delay(150);
        Assert.False(start.IsCompleted);
        ending.Dispose();

        using var next = await start.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(next);
    }

    [Fact]
    public void A_service_that_has_not_said_where_it_answers_is_named_all_the_same()
    {
        Assert.Equal(
            "another CapFrameX service is starting or ending; it has not said where it answers.", ServiceInstance.DescribeRunning(_folder));
    }

    [Fact]
    public void A_directory_that_cannot_be_made_is_an_error_and_no_running_service()
    {
        // A file is in the way.
        Directory.CreateDirectory(Path.GetDirectoryName(_folder.RuntimeDirectory)!);
        File.WriteAllText(_folder.RuntimeDirectory, string.Empty);

        Assert.ThrowsAny<IOException>(() => ServiceInstance.Claim(_folder, NoPatience));
    }

    private string Snapshot() => string.Join('\n', Directory.EnumerateFiles(_folder.RuntimeDirectory)
        .Where(file => Path.GetFileName(file) != ServiceInstance.FileName)
        .Select(file => $"{file} {File.GetLastWriteTimeUtc(file):O} {File.ReadAllText(file)}"));
}
