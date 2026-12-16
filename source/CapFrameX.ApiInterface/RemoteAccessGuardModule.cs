using EmbedIO;
using Serilog;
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

        public RemoteAccessGuardModule(RemoteAccessPolicy policy)
            : base("/")
        {
            _policy = policy;
        }

        public override bool IsFinalHandler => false;

        protected override Task OnRequestAsync(IHttpContext context)
        {
            string origin = context.Request.Headers["Origin"];

            if (!_policy.IsCallerAllowed(context.RemoteEndPoint?.Address)
                || !_policy.IsHostAllowed(context.Request.Headers["Host"])
                || !_policy.IsOriginAllowed(origin))
            {
                Log.Logger.Warning("Web server: refused {method} {path} from {remote} (host {host}, origin {origin})",
                    context.Request.HttpMethod, context.RequestedPath, context.RemoteEndPoint, context.Request.Headers["Host"], origin);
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
                    context.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, DELETE, OPTIONS";
                    context.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type, Authorization";
                    context.Response.StatusCode = 204;
                    context.SetHandled();
                }
            }

            return Task.CompletedTask;
        }
    }
}
