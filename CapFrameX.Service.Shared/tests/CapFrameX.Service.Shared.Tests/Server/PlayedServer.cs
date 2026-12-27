using System.Net;
using System.Text;
using CapFrameX.Service.Application.Server;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Server;

/// <summary>CapFrameX' server, played by the test, and folders of a service beside it.</summary>
public sealed class PlayedServer : HttpMessageHandler, IAppPaths, IPlatformInfo
{
    private readonly string _root = Directory.CreateTempSubdirectory("cfx-server-").FullName;

    public PlayedServer() => Way = new ProjectServer(this);

    public ProjectServer Way { get; }

    /// <summary>What it answers.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.Accepted);

    /// <summary>What was asked of it, with what came along.</summary>
    public List<(string What, string Body)> Heard { get; } = [];

    public string ConfigurationDirectory => _root;

    public string DataDirectory => _root;

    public string CaptureDirectory => _root;

    public string LogDirectory => Path.Combine(_root, "Logs");

    public string RuntimeDirectory => Path.Combine(_root, "Run");

    public bool IsPortable => true;

    public string Id => "test";

    public string Description => "Windows 11 10.0.26300";

    public string Architecture => "X64";

    public string ExecutableExtension => ".exe";

    public static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);

        lock (Heard)
        {
            Heard.Add(($"{request.Method} {request.RequestUri}", body));
        }

        return Answer(request);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
            Way.Dispose();
        }

        base.Dispose(disposing);
    }
}
