using EmbedIO;
using Serilog;
using System;
using System.Threading.Tasks;

namespace CapFrameX.ApiInterface
{
    /// <summary>
    /// Runs before every other module and refuses what <see cref="RemoteAccessPolicy"/> does not allow.
    /// An allowed browser origin gets CORS headers naming exactly that origin.
    /// </summary>
    public sealed class RemoteAccessGuardModule : WebModuleBase
    {
        private readonly RemoteAccessPolicy _policy;
        private readonly RefusalLog _refusalLog = new RefusalLog(TimeSpan.FromMinutes(1));

        public RemoteAccessGuardModule(RemoteAccessPolicy policy)
            : base("/")
        {
            _policy = policy;
        }

        public override bool IsFinalHandler => false;

        protected override Task OnRequestAsync(IHttpContext context)
        {
            string origin = context.Request.Headers["Origin"];
            string host = context.Request.Headers["Host"];
            string fetchSite = context.Request.Headers["Sec-Fetch-Site"];
            var remote = context.RemoteEndPoint?.Address;

            if (!_policy.IsCallerAllowed(remote)
                || !_policy.IsHostAllowed(host)
                || !_policy.IsBrowserRequestAllowed(origin, fetchSite, context.Request.Headers["Referer"]))
            {
                if (_refusalLog.ShouldLog($"{remote}|{host}|{origin}|{fetchSite}", Environment.TickCount64, out int suppressed))
                {
                    Log.Logger.Warning("Web server: refused {method} {path} from {remote} (host {host}, origin {origin}, fetch site {fetchSite}); {suppressed} more like it in the last minute",
                        context.Request.HttpMethod, context.RequestedPath, context.RemoteEndPoint, host, origin, fetchSite, suppressed);
                }

                context.Response.StatusCode = 403;
                context.SetHandled();
                return Task.CompletedTask;
            }

            if (!string.IsNullOrEmpty(origin))
            {
                context.Response.Headers["Access-Control-Allow-Origin"] = origin;
                context.Response.Headers["Vary"] = "Origin";

                if (context.Request.HttpVerb == HttpVerbs.Options)
                {
                    context.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
                    context.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type, Authorization";
                    context.Response.StatusCode = 204;
                    context.SetHandled();
                }
            }

            return Task.CompletedTask;
        }
    }
}
