using CapFrameX.Service.Api.Security;
using CapFrameX.Service.Api.Services;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace CapFrameX.Service.Api;

/// <summary>
/// The API as both composition roots consume it.
/// </summary>
/// <remarks>
/// Routes exist here and nowhere else: the Windows and the Linux host map the same endpoints, so
/// one frontend serves either platform and the contract cannot drift between them. A host adds its
/// platform services and calls these two methods.
/// </remarks>
public static class CapFrameXApiExtensions
{
    /// <summary>Registers the API's own services.</summary>
    /// <param name="services">The host's service collection.</param>
    /// <param name="options">What the host has to tell the API about itself.</param>
    public static IServiceCollection AddCapFrameXApi(this IServiceCollection services, CapFrameXApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddSingleton(options);
        services.AddSingleton(options.Token);
        services.AddSingleton(new LocalApiGuard(options.Token, options.Port, options.FrontendDevPort));

        services.AddControllers().AddApplicationPart(typeof(CapFrameXApiExtensions).Assembly);
        services.AddEndpointsApiExplorer();

        // The guard is what refuses a foreign origin; CORS only keeps the browser from discarding
        // a legitimate response.
        services.AddCors(cors => cors.AddPolicy(
            CorsPolicyName,
            policy => policy
                .WithOrigins(options.FrontendDevPort is { } dev
                    ? [$"http://localhost:{dev}", $"http://127.0.0.1:{dev}", .. AppOrigins]
                    : AppOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                // The page has another origin than the service, and reads no other headers: what an export is called is in the second.
                .WithExposedHeaders(OverlayPreviewHeaders.Game, HeaderNames.ContentDisposition)));

        services.AddSingleton<BridgeEventStream>();
        // One stream, two ways in: controllers take it directly, background work through the
        // interface it can reach from below the API.
        services.AddSingleton<IBridgeEventPublisher>(provider => provider.GetRequiredService<BridgeEventStream>());
        services.AddHostedService<BridgeHeartbeatService>();
        services.AddCapFrameXMcp();

        return services;
    }

    /// <summary>Puts the API into the request pipeline and maps its routes.</summary>
    /// <param name="app">The host's application.</param>
    public static WebApplication MapCapFrameXApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        RequirePlatformPorts(app.Services);

        // First, and with an access of its own: no web page may ask it, so nothing is said to one about what it may do.
        app.UseCapFrameXMcp();

        app.UseCors(CorsPolicyName);

        // In front of everything: on Windows this process is elevated, so an unguarded route would
        // lend administrator rights to whatever asked for it.
        app.UseMiddleware<LocalApiGuardMiddleware>();

        // Behind the guard: the live stream (/api/stream) is a WebSocket.
        app.UseWebSockets();

        app.MapControllers();

        return app;
    }

    /// <summary>
    /// Stops a host that forgot a platform port at start-up, where the missing registration is
    /// named, instead of at the first request that needs it.
    /// </summary>
    /// <remarks>
    /// The two the API itself reads. A host cannot leave them to a default: the shared core has no
    /// way to say which platform it runs on or where it was installed without asking the operating
    /// system, which it does not do. And with whose rights the user's files are touched: that one has a default, the service's own,
    /// which on Windows are an administrator's.
    /// </remarks>
    private static void RequirePlatformPorts(IServiceProvider services)
    {
        Require<IPlatformInfo>(services);
        Require<IInstallation>(services);
        Require<IUserFileAccess>(services);

        if (!ReferenceEquals(services.GetRequiredService<IUserFileAccess>(), UserFiles.Access))
        {
            throw new InvalidOperationException(
                $"The host registered an {nameof(IUserFileAccess)} and did not give it to {nameof(UserFiles)}, which has to be the first thing it does.");
        }
    }

    private static void Require<TPort>(IServiceProvider services)
        where TPort : class
    {
        if (services.GetService<TPort>() is null)
        {
            throw new InvalidOperationException(
                $"The host registered no {typeof(TPort).Name}. Every composition root registers the "
                + "platform ports of CapFrameX.Service.Core.Platform before it maps the API.");
        }
    }

    private const string CorsPolicyName = "CapFrameXFrontend";

    private static readonly string[] AppOrigins = ["app://capframex", "capframex://app"];
}
