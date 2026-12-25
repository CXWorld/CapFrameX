using System.IO.Compression;
using System.Text;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Tests.Capture;
using CapFrameX.Service.Records;
using Microsoft.Extensions.DependencyInjection;
using Session = CapFrameX.Service.Data.Models.Session;

namespace CapFrameX.Service.Application.Tests.Records;

/// <summary>Captures out of the database as files of 1.x, one or many, wherever the capture is kept.</summary>
public sealed class RecordExporterTests : IAsyncLifetime
{
    private Library _library = null!;

    public async Task InitializeAsync() => _library = await Library.CreateAsync();

    public async Task DisposeAsync() => await _library.DisposeAsync();

    [Fact]
    public async Task An_archive_has_a_file_for_every_capture_and_brings_them_all_back()
    {
        // One of each kind: captured here, imported, and only a file so far.
        await _library.Services.GetRequiredService<CaptureRecorder>().WriteAsync(RecordedCaptureTests.Request());
        await _library.ImportAsync(_library.Write("imported", HeldCaptureTests.Rich(), _library.Elsewhere));
        var file = _library.Write("a file");
        await _library.ScanAsync();
        var before = await _library.RecordsAsync();

        var (archive, names, comment) = await ArchiveAsync(null);

        Assert.Equal(3, names.Count);
        Assert.Contains("imported.json", names);
        Assert.Contains("a file.json", names);
        Assert.Contains(names, name => name.StartsWith("CapFrameX-Game-", StringComparison.Ordinal));
        Assert.Equal("CapFrameX export: 3 of 3", comment);
        Assert.EndsWith(comment, Encoding.UTF8.GetString(archive), StringComparison.Ordinal);

        await using var other = await Library.CreateAsync();
        using var unpacked = new ZipArchive(new MemoryStream(archive));
        unpacked.ExtractToDirectory(other.CaptureDirectory);
        Assert.Equal(File.ReadAllText(file), File.ReadAllText(Path.Combine(other.CaptureDirectory, "a file.json")));
        Assert.Equal(new RecordIndexResult(3, 0, 0, 0), await other.ScanAsync());
        Assert.Equal(Told(before), Told(await other.RecordsAsync()));

        static IEnumerable<string> Told(IEnumerable<Session> records) =>
            records.Select(record => $"{record.Hash} {record.GameName} {record.Comment} {record.CreatedAt:O} {record.FrameCount} {record.AverageFps} {record.P1Fps}").Order();
    }

    [Fact]
    public async Task Only_what_was_chosen_is_in_it_and_captures_of_one_name_do_not_cover_each_other()
    {
        foreach (var folder in new[] { "a", "b", "c" })
        {
            _library.Write("one", folder: Path.Combine(_library.CaptureDirectory, folder));
        }

        await _library.ScanAsync();
        var records = await _library.RecordsAsync();

        var (_, all, _) = await ArchiveAsync(null);
        var (_, two, comment) = await ArchiveAsync([records[0].Id, records[2].Id, records[0].Id, Guid.NewGuid()]);

        Assert.Equal(["one-2.json", "one-3.json", "one.json"], all.Order(StringComparer.Ordinal));
        Assert.Equal(["one-2.json", "one.json"], two.Order(StringComparer.Ordinal));
        Assert.Equal("CapFrameX export: 2 of 2", comment);
    }

    [Fact]
    public async Task What_cannot_be_read_is_named_and_the_others_are_there()
    {
        _library.Write("one");
        var gone = _library.Write("two");
        await _library.ScanAsync();
        File.Delete(gone);

        var (archive, names, comment) = await ArchiveAsync(null);

        Assert.Equal(["Not exported.txt", "one.json"], names.Order(StringComparer.Ordinal));
        Assert.Equal("CapFrameX export: 1 of 2", comment);
        using var read = new ZipArchive(new MemoryStream(archive));
        using var list = new StreamReader(read.GetEntry(RecordExporter.Missing)!.Open());
        Assert.Contains(gone, await list.ReadToEndAsync());
    }

    [Theory]
    [InlineData(@"C:\captures\one.json", null, "one.json")]
    [InlineData(null, "/home/me/two.json", "two.json")]
    [InlineData(null, @"..\..\Windows\System32\three.json", "three.json")]
    [InlineData(null, null, "CapFrameX-Game.exe-2026-12-25T")]
    public void A_file_is_called_what_the_capture_came_as_or_what_1x_would_call_it(string? pointsAt, string? cameFrom, string name) =>
        Assert.StartsWith(name, RecordExporter.NameOf(new Session { SourceFilePath = pointsAt, ImportedFrom = cameFrom, ProcessName = "Game.exe", CreatedAt = new DateTime(2026, 12, 25, 12, 0, 0) }), StringComparison.Ordinal);

    [Fact]
    public void No_name_leads_out_of_a_folder_or_is_too_long_for_one()
    {
        Assert.Matches(@"^CapFrameX-_[.][.]_[.][.]_x-[^\\/:]+[.]json$", RecordExporter.NameOf(new Session { ProcessName = @"\..\..\x" }));
        Assert.Equal(new string('a', 150) + ".json", RecordExporter.NameOf(new Session { ImportedFrom = new string('a', 400) + ".json" }));
    }

    private async Task<(byte[] Archive, IReadOnlyList<string> Names, string Comment)> ArchiveAsync(IReadOnlyList<Guid>? ids)
    {
        // As an answer of the web server: written from its beginning to its end, and never at once.
        using var to = new MemoryStream();
        await using var only = new ForwardOnly(to);
        await _library.WithAsync<RecordExporter, ExportedArchive>(async exporter => await exporter.WriteAsync(await exporter.FindAsync(ids), only));

        using var archive = new ZipArchive(new MemoryStream(to.ToArray()));

        return (to.ToArray(), [.. archive.Entries.Select(entry => entry.FullName)], archive.Comment);
    }

    private sealed class ForwardOnly(Stream inner) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() => throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.WriteAsync(buffer, offset, count, cancellationToken);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => inner.WriteAsync(buffer, cancellationToken);
    }
}
