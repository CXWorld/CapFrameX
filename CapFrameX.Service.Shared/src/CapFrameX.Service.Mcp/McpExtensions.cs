#nullable enable

using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Mcp.Server;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Mcp;

/// <summary>Registers the MCP server, and puts it into the pipeline of a service.</summary>
public static class McpExtensions
{
    /// <summary>Registers it. Off until the user switches it on, which needs no new start.</summary>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXMcp(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(provider =>
        {
            var settings = provider.GetService<SettingsStore>();

            return new McpGuard(provider.GetRequiredService<LocalApiGuard>(), () => settings?.Current.Mcp is { Enabled: true } mcp ? mcp.AccessToken : null);
        });
        services.AddSingleton<McpTools>();
        services.AddSingleton<McpServer>();

        // What the tools of 1.9 ask for.
        services.AddSingleton<IStatisticProvider>(provider => new FrametimeStatisticProvider(provider.GetRequiredService<AnalysisSettings>()));
        services.AddScoped<IAppConfiguration, AnalysisConfiguration>();
        services.AddScoped<ISystemInfo, SystemInfoOfService>();
        services.AddScoped<SensorsOfService>();
        services.AddScoped<ISensorService>(provider => provider.GetRequiredService<SensorsOfService>());
        services.AddScoped<ISensorConfig>(provider => provider.GetRequiredService<SensorsOfService>());

        return services;
    }

    /// <summary>
    /// Puts it in front of the API: it has an access of its own, and the token of the session opens it as little as its token opens the API.
    /// </summary>
    /// <param name="app">The host's application.</param>
    public static IApplicationBuilder UseCapFrameXMcp(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Map(McpServer.Path, server => server.Run(context => context.RequestServices.GetRequiredService<McpServer>().HandleAsync(context)));
    }
}
