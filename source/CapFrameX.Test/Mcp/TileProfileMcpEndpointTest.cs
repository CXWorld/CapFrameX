using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Mcp;
using CapFrameX.Mcp.Tools;
using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Integration;
using CapFrameX.View.OverlayDesignAuthoring;
using DryIoc;
using EmbedIO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reactive.Subjects;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CapFrameX.Test.Mcp
{
    /// <summary>
    /// A client's view of the tile tools: JSON-RPC over HTTP to the real MCP module, the real
    /// authoring service and a separate UI thread, as in CapFrameX.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class TileProfileMcpEndpointTest
    {
        private string _folder;
        private Subject<(string key, object value)> _changes;
        private OverlayDesignService _designService;
        private Thread _uiThread;
        private Dispatcher _dispatcher;
        private WebServer _server;
        private CancellationTokenSource _stop;
        private HttpClient _http;
        private string _endpoint;
        private const string AccessToken = "test-token";
        private int _requestId;

        [TestInitialize]
        public void Initialize()
        {
            _folder = Path.Combine(Path.GetTempPath(), "CapFrameX-mcp-tile-tests", Guid.NewGuid().ToString("N"));
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();
            configuration.Object.EnableHookFreeOverlay = true;
            _changes = new Subject<(string, object)>();
            configuration.SetupGet(config => config.OnValueChanged).Returns(_changes);
            _designService = new OverlayDesignService(_folder, configuration.Object, () => configuration.Object.IsOverlayActive = true);

            using var ready = new ManualResetEventSlim();
            _uiThread = new Thread(() =>
            {
                _dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            }) { IsBackground = true };
            _uiThread.SetApartmentState(ApartmentState.STA);
            _uiThread.Start();
            ready.Wait();

            var container = new Container();
            container.RegisterInstance<IOverlayDesignAuthoringService>(
                new OverlayDesignAuthoringService(_folder, _designService, null, _dispatcher, null));
            container.Register<TileProfileTools>(Reuse.Singleton);
            int port = FreePort();
            _endpoint = $"http://127.0.0.1:{port}/mcp";
            _server = new WebServer(options => options.WithUrlPrefix($"http://127.0.0.1:{port}/").WithMode(HttpListenerMode.EmbedIO))
                .WithModule(new McpModule("/mcp", AccessToken, container, typeof(McpModule).Assembly));
            _stop = new CancellationTokenSource();
            _ = _server.RunAsync(_stop.Token);
            Assert.IsTrue(SpinWait.SpinUntil(() => _server.State == WebServerState.Listening, TimeSpan.FromSeconds(10)),
                "The MCP test server did not start.");
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            _http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AccessToken);
        }

        [TestCleanup]
        public void Cleanup()
        {
            _http?.Dispose();
            _stop?.Cancel();
            _server?.Dispose();
            _dispatcher?.InvokeShutdown();
            _uiThread?.Join(TimeSpan.FromSeconds(5));
            _designService?.Dispose();
            _changes?.Dispose();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [TestMethod]
        public async Task TheToolListSaysWhichToolsOnlyRead()
        {
            var tools = (JArray)(await Request("tools/list", null))["result"]["tools"];

            var writing = tools.Where(tool => !(bool)tool["annotations"]["readOnlyHint"])
                .Select(tool => (string)tool["name"]).ToArray();

            CollectionAssert.AreEquivalent(new[]
            {
                "cfx_start_capture", "cfx_stop_capture",
                "cfx_set_config", "cfx_set_overlay_config", "cfx_toggle_overlay_entry", "cfx_set_overlay_entry",
                "cfx_set_osd_options", "cfx_set_logged_sensors", "cfx_set_record_comment",
                "cfx_create_tile_profile", "cfx_update_tile_profile", "cfx_import_tile_profile", "cfx_edit_tile_profile",
                "cfx_rename_tile_profile", "cfx_delete_tile_profile", "cfx_activate_tile_profile", "cfx_deactivate_tile_profile",
                "cfx_open_tile_editor"
            }, writing);
        }

        [TestMethod]
        public async Task AClientCreatesRendersAndEditsAProfile()
        {
            var initialized = await Request("initialize", new JObject { ["protocolVersion"] = "2024-11-05" });
            StringAssert.Contains((string)initialized["result"]["instructions"], "cfx_get_tile_design_guide",
                "Clients learn from the server instructions where the design format is documented.");
            var tools = (JArray)(await Request("tools/list", null))["result"]["tools"];
            var names = tools.Select(tool => (string)tool["name"]).ToArray();
            CollectionAssert.IsSubsetOf(new[] { "cfx_get_tile_design_guide", "cfx_create_tile_profile", "cfx_render_tile_profile", "cfx_edit_tile_profile" }, names);

            var created = await CallText("cfx_create_tile_profile", new JObject
            {
                ["name"] = "Over HTTP",
                ["document"] = JObject.Parse(@"{ ""width"": 300, ""tiles"": [
                    { ""kind"": ""text"", ""text"": ""CapFrameX"", ""columnSpan"": 2 },
                    { ""kind"": ""metric"", ""key"": ""fps"", ""label"": ""FPS"" },
                    { ""kind"": ""gauge"", ""key"": ""gpuLoad"", ""label"": ""GPU"", ""unit"": ""%"" } ] }")
            });
            Assert.AreEqual("Over HTTP", (string)created["profile"]["name"]);
            Assert.AreEqual(3, ((JArray)created["outline"]["tiles"]).Count);

            var render = await Call("cfx_render_tile_profile", new JObject { ["profile"] = "Over HTTP", ["liveValues"] = false });
            var content = (JArray)render["result"]["content"];
            Assert.AreEqual("image", (string)content[0]["type"]);
            Assert.AreEqual("image/png", (string)content[0]["mimeType"]);
            CollectionAssert.AreEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, Convert.FromBase64String((string)content[0]["data"]).Take(4).ToArray());
            Assert.AreEqual(3, ((JArray)JObject.Parse((string)content[1]["text"])["tiles"]).Count);

            var edited = await CallText("cfx_edit_tile_profile", new JObject
            {
                ["profile"] = "Over HTTP",
                ["operations"] = JArray.Parse(@"[ { ""op"": ""updateTile"", ""path"": ""1"", ""values"": { ""valueSize"": 44 } } ]"),
                ["includeDocument"] = true
            });
            Assert.AreEqual(44, (double)edited["document"]["tiles"][1]["valueSize"]);

            var rejected = await Call("cfx_edit_tile_profile", new JObject
            {
                ["profile"] = "Over HTTP",
                ["operations"] = JArray.Parse(@"[ { ""op"": ""updateTile"", ""path"": ""9"", ""values"": { ""label"": ""x"" } } ]")
            });
            Assert.IsTrue((bool)rejected["result"]["isError"]);
            StringAssert.Contains((string)rejected["result"]["content"][0]["text"], "Operation 0 (updateTile)");
        }

        [TestMethod]
        public async Task AClientImportsAWholeDesignFileAsObjectOrText()
        {
            var document = new OsdDesignDocument { Name = "From my tool", Width = 300, Columns = 1 };
            document.Tiles.Add(new OsdDesignTile { Kind = "text", Label = "Date", Text = "2026-12-15" });
            document.Tiles.Add(new OsdDesignTile { Kind = "gauge", Key = "gpuLoad", Label = "GPU", Unit = "%", Height = 300, GaugeValueSize = 48 });
            string file = document.ToJson();

            var asObject = await CallText("cfx_import_tile_profile", new JObject { ["design"] = Verbatim(file) });
            var asText = await CallText("cfx_import_tile_profile", new JObject { ["design"] = file, ["name"] = "As text" });

            Assert.AreEqual("From my tool", (string)asObject["profile"]["name"], "Without a name the profile takes the file's.");
            Assert.IsFalse((bool)asObject["import"]["isMapped"], "Without this machine's readings the design is kept as it came.");
            var store = new OverlayDesignProfileStore(_folder, json => OsdDesignDocument.FromJson(json).ToJson());
            foreach (var result in new[] { asObject, asText })
            {
                var saved = OsdDesignDocument.FromJson(store.Get((string)result["profile"]["id"]).DesignJson);
                Assert.AreEqual("2026-12-15", saved.Tiles[0].Text, "A date-like text arrives as it was sent.");
                Assert.AreEqual((300.0, 48.0), (saved.Tiles[1].Height, saved.Tiles[1].GaugeValueSize));
            }

            var rejected = await Call("cfx_import_tile_profile", new JObject
            {
                ["design"] = JObject.Parse(@"{ ""tiles"": [ { ""kind"": ""text"", ""text"": ""x"" } ] }"),
                ["name"] = "Tile document"
            });
            Assert.IsTrue((bool)rejected["result"]["isError"]);
            StringAssert.Contains((string)rejected["result"]["content"][0]["text"], "cfx_create_tile_profile");
        }

        // As a client sends a file it read: strings that look like dates stay strings.
        private static JToken Verbatim(string json)
        {
            using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(json)) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
            return JToken.ReadFrom(reader);
        }

        private async Task<JObject> CallText(string tool, JObject arguments)
        {
            var response = await Call(tool, arguments);
            Assert.IsNull(response["result"]["isError"], (string)response["result"]["content"]?[0]?["text"]);
            return JObject.Parse((string)response["result"]["content"][0]["text"]);
        }

        private Task<JObject> Call(string tool, JObject arguments) =>
            Request("tools/call", new JObject { ["name"] = tool, ["arguments"] = arguments });

        [TestMethod]
        public async Task RequestsWithoutTheTokenOrWithoutAJsonBodyAreRefused()
        {
            const string ping = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";
            using var anonymous = new HttpClient();
            using var withoutToken = await anonymous.PostAsync(_endpoint, new StringContent(ping, Encoding.UTF8, "application/json"));
            Assert.AreEqual(HttpStatusCode.Unauthorized, withoutToken.StatusCode);

            anonymous.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AccessToken + "x");
            using var wrongToken = await anonymous.PostAsync(_endpoint, new StringContent(ping, Encoding.UTF8, "application/json"));
            Assert.AreEqual(HttpStatusCode.Unauthorized, wrongToken.StatusCode);

            using var plainText = await _http.PostAsync(_endpoint, new StringContent(ping, Encoding.UTF8, "text/plain"));
            Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, plainText.StatusCode, "A browser sends text/plain without a preflight.");

            Assert.IsNotNull((await Request("ping", null))["result"]);
        }

        private async Task<JObject> Request(string method, JObject parameters)
        {
            var request = new JObject { ["jsonrpc"] = "2.0", ["id"] = ++_requestId, ["method"] = method };
            if (parameters != null) request["params"] = parameters;
            using var response = await _http.PostAsync(_endpoint, new StringContent(request.ToString(), Encoding.UTF8, "application/json"));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            return JObject.Parse(await response.Content.ReadAsStringAsync());
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
