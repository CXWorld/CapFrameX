using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using CapFrameX.Service.Api.Hosting;
using CapFrameX.Service.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The two streams carry the session's token in their address, and nothing of it may be logged: not by the web server, not by a
/// refusal, not by an error. On a real web server, whose lines a test server does not write.
/// </summary>
public sealed class TokenInLogTests : IAsyncLifetime
{
    private const string Token = "SecretSecretSecretSecretSecretSecretSecretS";
    private const string Wrong = "WrongWrongWrongWrongWrongWrongWrongWrongWro";

    private readonly Lines _lines = new();
    private WebApplication? _app;
    private int _port;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    /// <param name="levels">Whether the host sets the levels of CapFrameX.</param>
    /// <param name="settings">What somebody has set besides, in a file or the environment.</param>
    private async Task StartAsync(bool levels = true, params (string Key, string Value)[] settings)
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, (string?)setting.Value)));
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(_lines);

        if (levels)
        {
            builder.Logging.AddCapFrameXLevels();
        }

        builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(_port));
        builder.Services.AddTestPlatform();
        builder.Services.AddCapFrameXApi(new CapFrameXApiOptions { Token = new SessionToken(Token), Port = _port });

        _app = builder.Build();
        _app.MapCapFrameXApi();
        // Behind the guard and below one of the two paths: an error while a stream is answered.
        _app.MapGet("/api/events/broken", _ => throw new InvalidOperationException("Broken."));
        await _app.StartAsync();
    }

    /// <summary>Everything a client does with a token in the address, right and wrong.</summary>
    private async Task UseBothStreamsAsync()
    {
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };

        foreach (var token in new[] { Token, Wrong })
        {
            using (await client.GetAsync($"/api/events?access_token={token}", HttpCompletionOption.ResponseHeadersRead))
            {
            }

            using (await client.GetAsync($"/api/stream?access_token={token}"))
            {
            }

            using (await client.GetAsync($"/api/health?access_token={token}"))
            {
            }

            using (await client.GetAsync($"/api/events/broken?access_token={token}"))
            {
            }

            using (await client.GetAsync($"/api/events/there-is-none?access_token={token}"))
            {
            }

            using var socket = new ClientWebSocket();

            try
            {
                await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{_port}/api/stream?access_token={token}"), default);
                await socket.SendAsync(Encoding.UTF8.GetBytes("{ this is no message"), WebSocketMessageType.Text, true, default);
            }
            catch (WebSocketException)
            {
                // The wrong token.
            }

            // A request line the web server cannot read, which it has to complain about.
            using var raw = new TcpClient();
            await raw.ConnectAsync(IPAddress.Loopback, _port);
            await raw.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"GET /api/events?access_token={token} HTTP/9.9\r\n\r\n"));
            _ = await raw.GetStream().ReadAsync(new byte[1024]);
        }

        await _app!.StopAsync();
    }

    [Fact]
    public async Task No_line_carries_a_token_warnings_and_errors_included()
    {
        await StartAsync();
        await UseBothStreamsAsync();

        // The lines the test is about were written: a refusal, and an error with its exception.
        Assert.Contains(_lines.All, line => line.Contains("Refused GET /api/events: InvalidToken", StringComparison.Ordinal));
        Assert.Contains(_lines.All, line => line.Contains("Broken.", StringComparison.Ordinal));
        Assert.DoesNotContain(_lines.All, line => line.Contains(Token, StringComparison.Ordinal) || line.Contains(Wrong, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_setting_for_the_framework_does_not_bring_the_addresses_back()
    {
        await StartAsync(levels: true, ("Logging:LogLevel:Default", "Trace"), ("Logging:LogLevel:Microsoft", "Trace"),
            ("Logging:LogLevel:Microsoft.AspNetCore", "Information"), ("Logging:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", "Information"));
        await UseBothStreamsAsync();

        Assert.DoesNotContain(_lines.All, line => line.Contains(Token, StringComparison.Ordinal) || line.Contains(Wrong, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_the_levels_the_web_server_writes_it()
    {
        // Why they are there, and that the lines above are looked for where they would be.
        await StartAsync(levels: false);
        await UseBothStreamsAsync();

        Assert.Contains(_lines.All, line => line.Contains(Token, StringComparison.Ordinal));
        Assert.All(
            _lines.All.Where(line => line.Contains(Token, StringComparison.Ordinal) || line.Contains(Wrong, StringComparison.Ordinal)),
            line =>
            {
                var written = TokenRedaction.Redact(line, new SessionToken(Token));

                Assert.DoesNotContain(Token, written);
                Assert.DoesNotContain(Wrong, written);
            });
    }

    /// <summary>Every line with its scopes and its exception, as any provider could write it.</summary>
    private sealed class Lines : ILoggerProvider, ISupportExternalScope
    {
        private IExternalScopeProvider? _scopes;

        public ConcurrentQueue<string> All { get; } = new();

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(Lines owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var line = new StringBuilder($"{logLevel} {category}: {formatter(state, exception)} {exception}");

                if (state is IEnumerable<KeyValuePair<string, object?>> values)
                {
                    line.AppendJoin(' ', values.Select(value => $"{value.Key}={value.Value}"));
                }

                owner._scopes?.ForEachScope((scope, text) => text.Append(" scope ").Append(
                    scope is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(' ', pairs) : scope?.ToString()), line);
                owner.All.Enqueue(line.ToString());
            }
        }
    }
}
