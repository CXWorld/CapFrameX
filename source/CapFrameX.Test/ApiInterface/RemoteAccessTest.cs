using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using CapFrameX.ApiInterface;
using CapFrameX.Mcp.Tools;
using CapFrameX.Remote;
using EmbedIO;
using EmbedIO.Actions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.ApiInterface
{
    /// <summary>
    /// The embedded web server listens on every interface and the app runs elevated. Until 2026-12-16
    /// it answered any caller with CORS "*", so a website in the user's browser, a page that rebinds its
    /// DNS name to 127.0.0.1 and any host on the network could use it.
    /// </summary>
    [TestClass]
    public class RemoteAccessTest
    {
        [TestMethod]
        public void OnlyLoopbackCallersUnlessTheNetworkIsAllowed()
        {
            var local = new RemoteAccessPolicy(allowNetwork: false, "GAMING-PC");
            var network = new RemoteAccessPolicy(allowNetwork: true, "GAMING-PC");

            Assert.IsTrue(local.IsCallerAllowed(IPAddress.Loopback));
            Assert.IsTrue(local.IsCallerAllowed(IPAddress.IPv6Loopback));
            Assert.IsFalse(local.IsCallerAllowed(IPAddress.Parse("192.168.1.20")));
            Assert.IsTrue(network.IsCallerAllowed(IPAddress.Parse("192.168.1.20")));
        }

        [TestMethod]
        public void TheNetworkSettingTakesEffectWithoutARestart()
        {
            bool allowNetwork = false;
            var policy = new RemoteAccessPolicy(() => allowNetwork, "GAMING-PC");
            var lanDevice = IPAddress.Parse("192.168.1.20");

            Assert.IsFalse(policy.IsCallerAllowed(lanDevice));
            allowNetwork = true;
            Assert.IsTrue(policy.IsCallerAllowed(lanDevice));
            allowNetwork = false;
            Assert.IsFalse(policy.IsCallerAllowed(lanDevice));
        }

        [TestMethod]
        public void WithNetworkAccessOnlyDevicesOfTheLocalNetworkMayCall()
        {
            var network = new RemoteAccessPolicy(allowNetwork: true, "GAMING-PC");

            foreach (var address in new[] { "10.0.0.7", "172.20.1.2", "192.168.1.20", "169.254.3.4", "100.101.102.103", "fd12::7", "fe80::1", "::ffff:192.168.1.20" })
                Assert.IsTrue(network.IsCallerAllowed(IPAddress.Parse(address)), address);

            foreach (var address in new[] { "203.0.113.7", "8.8.8.8", "2001:db8::7", "::ffff:203.0.113.7" })
                Assert.IsFalse(network.IsCallerAllowed(IPAddress.Parse(address)), address);
        }

        [TestMethod]
        public void MappedAndWholeLoopbackRangeCallersAreLocal()
        {
            var local = new RemoteAccessPolicy(allowNetwork: false, "GAMING-PC");

            foreach (var address in new[] { "127.0.0.2", "::ffff:127.0.0.1", "::ffff:127.0.0.2" })
                Assert.IsTrue(local.IsCallerAllowed(IPAddress.Parse(address)), address);
        }

        [TestMethod]
        public void TheHostHasToNameThisMachineOrAnAddress()
        {
            var policy = new RemoteAccessPolicy(allowNetwork: true, "GAMING-PC", "gaming-pc.local");

            foreach (var host in new[] { "localhost:1337", "127.0.0.1:1337", "[::1]:1337", "192.168.1.5:1337", "gaming-pc:1337", "GAMING-PC.local", "localhost.:1337", "gaming-pc.local." })
                Assert.IsTrue(policy.IsHostAllowed(host), host);

            foreach (var host in new[] { "rebind.example.com:1337", "gaming-pc.example.com", "", null })
                Assert.IsFalse(policy.IsHostAllowed(host), host ?? "null");
        }

        [TestMethod]
        public void BrowserPagesOnlyFromThisMachineOrTheLocalNetwork()
        {
            var local = new RemoteAccessPolicy(allowNetwork: false, "GAMING-PC");
            var network = new RemoteAccessPolicy(allowNetwork: true, "GAMING-PC");

            Assert.IsTrue(local.IsOriginAllowed(null), "Clients that are no browser page send no Origin.");
            Assert.IsTrue(local.IsOriginAllowed("http://localhost:8080"));
            Assert.IsTrue(local.IsOriginAllowed("http://127.0.0.1:3000"));
            Assert.IsFalse(local.IsOriginAllowed("http://192.168.1.5"));
            Assert.IsTrue(network.IsOriginAllowed("http://192.168.1.5"));

            foreach (var origin in new[] { "https://example.com", "http://203.0.113.7", "null", "file://", "chrome-extension://abc", "https://absolute", "http://absolute:8080" })
            {
                Assert.IsFalse(local.IsOriginAllowed(origin), origin);
                Assert.IsFalse(network.IsOriginAllowed(origin), origin);
            }
        }

        [TestMethod]
        public void ObsBrowserSourcesWithALocalFileAreAllowed()
        {
            // OBS serves a browser source's local file as http://absolute/<path>; only OBS on this
            // machine produces that origin.
            var local = new RemoteAccessPolicy(allowNetwork: false, "GAMING-PC");

            Assert.IsTrue(local.IsOriginAllowed("http://absolute"));
        }

        [TestMethod]
        public void ARequestOfAWebsiteWithoutOriginIsRefused()
        {
            // An image or script tag of a website sends no Origin, but every current browser names the
            // relation in Sec-Fetch-Site; tools on this machine send neither.
            var local = new RemoteAccessPolicy(allowNetwork: false, "GAMING-PC");

            Assert.IsTrue(local.IsBrowserRequestAllowed(null, null, null), "a tool");
            Assert.IsTrue(local.IsBrowserRequestAllowed(null, "none", null), "an address typed into the browser");
            Assert.IsTrue(local.IsBrowserRequestAllowed(null, "same-origin", null));
            Assert.IsTrue(local.IsBrowserRequestAllowed(null, "cross-site", "http://absolute/C:/Overlays/cfx.html"), "an OBS page's image");
            Assert.IsTrue(local.IsBrowserRequestAllowed(null, "same-site", "http://localhost:8080/overlay.html"));
            Assert.IsFalse(local.IsBrowserRequestAllowed(null, "cross-site", null));
            Assert.IsFalse(local.IsBrowserRequestAllowed(null, "cross-site", "https://example.com/page"));
            Assert.IsFalse(local.IsBrowserRequestAllowed("https://example.com", "cross-site", null));
            Assert.IsTrue(local.IsBrowserRequestAllowed("http://localhost:8080", "same-site", null));
        }

        [TestMethod]
        public async Task TheGuardRefusesForeignOriginsAndNamesTheAllowedOrigin()
        {
            int port = FreePort();
            using var server = new WebServer(options => options.WithUrlPrefix($"http://127.0.0.1:{port}/").WithMode(HttpListenerMode.EmbedIO))
                .WithModule(new RemoteAccessGuardModule(new RemoteAccessPolicy(allowNetwork: false)))
                .WithModule(new ActionModule("/", HttpVerbs.Any, context => context.SendStringAsync("ok", "text/plain", System.Text.Encoding.UTF8)));
            using var stop = new CancellationTokenSource();
            _ = server.RunAsync(stop.Token);
            Assert.IsTrue(SpinWait.SpinUntil(() => server.State == WebServerState.Listening, TimeSpan.FromSeconds(10)));

            using var http = new HttpClient();
            string url = $"http://127.0.0.1:{port}/api/osd";

            using (var plain = await http.GetAsync(url))
                Assert.AreEqual(HttpStatusCode.OK, plain.StatusCode);

            using (var website = await Send(http, url, request => request.Headers.Add("Origin", "https://example.com")))
            {
                Assert.AreEqual(HttpStatusCode.Forbidden, website.StatusCode);
                Assert.IsFalse(website.Headers.Contains("Access-Control-Allow-Origin"));
            }

            using (var localPage = await Send(http, url, request => request.Headers.Add("Origin", "http://localhost:8080")))
            {
                Assert.AreEqual(HttpStatusCode.OK, localPage.StatusCode);
                CollectionAssert.AreEqual(new[] { "http://localhost:8080" }, new System.Collections.Generic.List<string>(localPage.Headers.GetValues("Access-Control-Allow-Origin")));
            }

            using (var websiteImage = await Send(http, url, request => request.Headers.Add("Sec-Fetch-Site", "cross-site")))
                Assert.AreEqual(HttpStatusCode.Forbidden, websiteImage.StatusCode);

            stop.Cancel();
        }

        [TestMethod]
        public void ARemoteCaptureMayOnlyWriteBelowTheCaptureRoot()
        {
            const string root = @"C:\Users\Player\Documents\CapFrameX\Captures";

            Assert.IsTrue(CaptureController.IsAllowedRecordDirectory(null, root));
            Assert.IsTrue(CaptureController.IsAllowedRecordDirectory(root, root));
            Assert.IsTrue(CaptureController.IsAllowedRecordDirectory(root + @"\Benchmarks", root));
            Assert.IsFalse(CaptureController.IsAllowedRecordDirectory(@"C:\Windows\System32", root));
            Assert.IsFalse(CaptureController.IsAllowedRecordDirectory(root + @"\..\..\Desktop", root));
            Assert.IsFalse(CaptureController.IsAllowedRecordDirectory(@"\\attacker\share", root));
            Assert.IsFalse(CaptureController.IsAllowedRecordDirectory("Captures", root));
        }

        [TestMethod]
        public void McpRecordIdsAreLocalFilesOnly()
        {
            Assert.IsTrue(McpRecordPath.IsLocal(@"C:\Captures\CapFrameX-game.exe-2026-12-16.json"));
            Assert.IsFalse(McpRecordPath.IsLocal(@"\\attacker\share\x.json"));
            Assert.IsFalse(McpRecordPath.IsLocal(@"\\?\C:\Captures\x.json"));
            Assert.IsFalse(McpRecordPath.IsLocal("//attacker/share/x.json"));
            Assert.IsFalse(McpRecordPath.IsLocal(@"Captures\x.json"));
            Assert.IsFalse(McpRecordPath.Exists(@"\\localhost\C$\Windows\win.ini"));
            Assert.IsTrue(McpRecordPath.IsLocal("C:/Captures/x.json"));

            // \??\ is the NT form of \\?\: Windows opens \??\UNC\host\share over the network.
            Assert.IsFalse(McpRecordPath.IsLocal(@"\??\UNC\attacker\share\x.json"));
            Assert.IsFalse(McpRecordPath.IsLocal(@"\??\C:\Captures\x.json"));
            Assert.IsFalse(McpRecordPath.Exists(@"\??\UNC\localhost\C$\Windows\win.ini"));
            Assert.IsFalse(McpRecordPath.IsLocal("C:x.json"));
        }

        [TestMethod]
        public void ARepeatedRefusalIsLoggedOncePerMinuteWithItsCount()
        {
            var log = new RefusalLog(TimeSpan.FromMinutes(1));

            Assert.IsTrue(log.ShouldLog("obs", 0, out int suppressed));
            Assert.AreEqual(0, suppressed);
            Assert.IsFalse(log.ShouldLog("obs", 3_000, out _));
            Assert.IsFalse(log.ShouldLog("obs", 6_000, out _));
            Assert.IsTrue(log.ShouldLog("scanner", 7_000, out _), "Another refusal is logged at once.");
            Assert.IsTrue(log.ShouldLog("obs", 61_000, out suppressed));
            Assert.AreEqual(2, suppressed);
        }

        private static async Task<HttpResponseMessage> Send(HttpClient http, string url, Action<HttpRequestMessage> configure)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            configure(request);
            return await http.SendAsync(request);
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
