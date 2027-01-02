#nullable enable

using System.Text;
using CapFrameX.Mcp;
using CapFrameX.Mcp.Protocol;
using CapFrameX.Service.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Service.Mcp.Server;

/// <summary>
/// The MCP server at <c>/mcp</c>: JSON-RPC over HTTP, one answer to one request, as CapFrameX 1.9 speaks it.
/// </summary>
/// <param name="tools">The tools.</param>
/// <param name="guard">Who may ask.</param>
/// <param name="logger">Hears what was done, and why something was not.</param>
internal sealed class McpServer(McpTools tools, McpGuard guard, ILogger<McpServer> logger)
{
    /// <summary>Where it answers.</summary>
    public const string Path = McpProtocol.EndpointPath;

    /// <summary>The longest request. A design, the longest thing there is to send, has at most one megabyte.</summary>
    public const long LongestRequest = 4 * 1024 * 1024;

    private const string Instructions =
        "Tools of the running CapFrameX service: recorded captures and their statistics, captures of the running game, sensors, power measurement devices and the overlay. "
        + "Before creating or changing an overlay design (a tile profile), call cfx_get_tile_design_guide, and check every change with cfx_render_tile_profile.";

    // A text that looks like a date stays a text: read as a date it would come back in another form.
    private static readonly JsonSerializerSettings Verbatim = new() { DateParseHandling = DateParseHandling.None };

    private static readonly string Version = typeof(McpServer).Assembly.GetName().Version?.ToString(3) ?? "2.0";

    /// <summary>Answers a request.</summary>
    /// <param name="context">The request.</param>
    public async Task HandleAsync(HttpContext context)
    {
        var decision = guard.Evaluate(context.Request.Headers.Host.ToString(), context.Request.Headers.Origin.ToString(), context.Request.Headers.Authorization.ToString());

        if (decision != McpDecision.Allow || context.Request.Path.HasValue)
        {
            if (decision is not (McpDecision.Allow or McpDecision.Off))
            {
                logger.LogWarning("Refused a request to the MCP server: {Reason}.", decision);
            }

            context.Response.StatusCode = decision switch
            {
                McpDecision.Foreign => StatusCodes.Status403Forbidden,
                McpDecision.Unauthorized => StatusCodes.Status401Unauthorized,
                _ => StatusCodes.Status404NotFound,
            };

            if (decision == McpDecision.Unauthorized)
            {
                context.Response.Headers.WWWAuthenticate = "Bearer";
            }

            return;
        }

        // There is no stream to listen at, and no session to end.
        if (!HttpMethods.IsPost(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = HttpMethods.Post;

            return;
        }

        if (context.Request.ContentType?.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase) != true)
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;

            return;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = LongestRequest;
        }

        var answer = await AnswerAsync(context);

        if (answer is null)
        {
            context.Response.StatusCode = StatusCodes.Status202Accepted;

            return;
        }

        var body = JsonConvert.SerializeObject(answer);

        // A client says which of the two forms it reads; most read both and want the stream.
        if (context.Request.Headers.Accept.ToString().Contains("text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.ContentType = "text/event-stream";
            body = $"event: message\ndata: {body}\n\n";
        }
        else
        {
            context.Response.ContentType = "application/json";
        }

        await context.Response.WriteAsync(body, Encoding.UTF8, context.RequestAborted);
    }

    /// <summary>The answer, or <c>null</c> for a message that wants none.</summary>
    private async Task<JsonRpcResponse?> AnswerAsync(HttpContext context)
    {
        JsonRpcRequest? request;

        try
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body, context.RequestAborted);
            request = JsonConvert.DeserializeObject<JsonRpcRequest>(Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length), Verbatim);
        }
        catch (JsonException)
        {
            return JsonRpcResponse.ErrorResult(null, McpProtocol.ErrorCodes.ParseError, "Parse error");
        }

        if (string.IsNullOrEmpty(request?.Method))
        {
            return JsonRpcResponse.ErrorResult(null, McpProtocol.ErrorCodes.InvalidRequest, "Invalid JSON-RPC request");
        }

        if (request.IsNotification)
        {
            return null;
        }

        return request.Method switch
        {
            McpProtocol.Methods.Initialize => JsonRpcResponse.OkResult(request.Id, new InitializeResult
            {
                ProtocolVersion = McpProtocol.Version,
                Capabilities = new ServerCapabilities(),
                ServerInfo = new ServerInfo { Name = McpProtocol.ServerName, Version = Version },
                Instructions = Instructions,
            }),
            McpProtocol.Methods.Ping => JsonRpcResponse.OkResult(request.Id, new JObject()),
            McpProtocol.Methods.ToolsList => JsonRpcResponse.OkResult(request.Id, new ToolsListResult
            {
                Tools = [.. tools.All.Select(tool => new ToolDefinition
                {
                    Name = tool.Name,
                    Description = tool.Description,
                    InputSchema = tool.InputSchema,
                    Annotations = new ToolAnnotations { ReadOnlyHint = tool.ReadOnly },
                })],
            }),
            McpProtocol.Methods.ToolsCall => await CallAsync(request, context.RequestServices),
            _ => JsonRpcResponse.ErrorResult(request.Id, McpProtocol.ErrorCodes.MethodNotFound, $"Method '{request.Method}' not found"),
        };
    }

    private async Task<JsonRpcResponse> CallAsync(JsonRpcRequest request, IServiceProvider services)
    {
        ToolsCallParams? call;

        try
        {
            call = request.Params?.ToObject<ToolsCallParams>();
        }
        catch (JsonException exception)
        {
            return JsonRpcResponse.ErrorResult(request.Id, McpProtocol.ErrorCodes.InvalidParams, exception.Message);
        }

        if (string.IsNullOrEmpty(call?.Name) || tools.Find(call.Name) is not { } tool)
        {
            return JsonRpcResponse.ErrorResult(request.Id, McpProtocol.ErrorCodes.InvalidParams, $"Tool '{call?.Name}' not found");
        }

        var result = new ToolsCallResult();

        try
        {
            if (!tool.ReadOnly)
            {
                logger.LogInformation("An MCP client uses {Tool}.", tool.Name);
            }

            var answer = await McpTools.CallAsync(tool, call.Arguments, services);

            result.Content.AddRange(answer is McpToolResult blocks
                ? blocks.Content.Select(ToolContent.FromBlock)
                : [ToolContent.FromText(answer as string ?? JsonConvert.SerializeObject(answer))]);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // It is the client that has to know: a tool says what was wrong with a request by throwing, as in 1.9.
            logger.LogInformation("The MCP tool {Tool} refused: {Reason}", tool.Name, exception.Message);
            result.Content.Add(ToolContent.FromText(exception.Message));
            result.IsError = true;
        }

        return JsonRpcResponse.OkResult(request.Id, result);
    }
}
