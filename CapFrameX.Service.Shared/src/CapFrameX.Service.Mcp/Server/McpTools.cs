#nullable enable

using System.ComponentModel;
using System.Reflection;
using CapFrameX.Mcp.Attributes;
using CapFrameX.Mcp.Schema;
using CapFrameX.Mcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Service.Mcp.Server;

/// <summary>The tools there are, found by their attributes, and how one is called.</summary>
/// <remarks>As 1.9's registry does it, which hangs on that program's container. A tool whose class needs something this service has not is not offered.</remarks>
internal sealed class McpTools
{
    // Tools of 1.9's classes without a meaning here: the editor is a page in a window that is not the service's.
    private static readonly HashSet<string> NotHere = ["cfx_open_tile_editor"];

    private readonly SortedDictionary<string, McpToolDescriptor> _tools = new(StringComparer.Ordinal);

    /// <summary>Finds the tools.</summary>
    /// <param name="services">What their classes are made with.</param>
    public McpTools(IServiceProviderIsService services)
    {
        var classes = typeof(McpTools).Assembly.GetTypes().Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null);

        foreach (var type in classes.Where(type => CanBeMade(type, services, [])))
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                if (method.GetCustomAttribute<McpServerToolAttribute>() is { } tool && !NotHere.Contains(tool.Name))
                {
                    _tools.Add(tool.Name, new McpToolDescriptor
                    {
                        Name = tool.Name,
                        Description = ToolTexts.Of(tool.Description),
                        ReadOnly = tool.ReadOnly,
                        Method = method,
                        Parameters = method.GetParameters(),
                        InputSchema = ToolTexts.Of(JsonSchemaBuilder.BuildSchemaForParameters(method.GetParameters())),
                    });
                }
            }
        }
    }

    /// <summary>All of them, A to Z.</summary>
    public IReadOnlyCollection<McpToolDescriptor> All => _tools.Values;

    /// <summary>One by its name.</summary>
    public McpToolDescriptor? Find(string name) => _tools.GetValueOrDefault(name);

    /// <summary>Calls a tool.</summary>
    /// <param name="tool">Which.</param>
    /// <param name="arguments">What for.</param>
    /// <param name="services">The services of this request.</param>
    public static async Task<object?> CallAsync(McpToolDescriptor tool, JObject? arguments, IServiceProvider services)
    {
        var values = tool.Parameters.Select(parameter => arguments is not null && arguments.TryGetValue(parameter.Name!, StringComparison.Ordinal, out var given) && given.Type != JTokenType.Null
            ? Convert(given, parameter)
            : parameter.HasDefaultValue ? parameter.DefaultValue
            : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null).ToArray();

        var answer = tool.Method.Invoke(tool.Method.IsStatic ? null : Make(tool.Method.DeclaringType!, services), BindingFlags.DoNotWrapExceptions, null, values, null);

        if (answer is not Task task)
        {
            return answer;
        }

        await task;

        return task.GetType().GetProperty(nameof(Task<object>.Result))?.GetValue(task);
    }

    /// <summary>Whether a class of tools, and those it is made of, have all they need.</summary>
    private static bool CanBeMade(Type type, IServiceProviderIsService services, HashSet<Type> within) =>
        within.Add(type) && (type.GetConstructors().FirstOrDefault()?.GetParameters() ?? []).All(parameter => parameter.HasDefaultValue || services.IsService(parameter.ParameterType)
            || (IsToolClass(parameter.ParameterType) && CanBeMade(parameter.ParameterType, services, within)));

    /// <summary>Makes one for a request: what it reads, as the database, belongs to that.</summary>
    private static object Make(Type type, IServiceProvider services) => type.GetConstructors()[0] is var constructor
        ? constructor.Invoke([.. constructor.GetParameters().Select(parameter => services.GetService(parameter.ParameterType)
            ?? (IsToolClass(parameter.ParameterType) ? Make(parameter.ParameterType, services) : parameter.DefaultValue))])
        : throw new InvalidOperationException();

    private static bool IsToolClass(Type type) => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null;

    private static object? Convert(JToken given, ParameterInfo parameter)
    {
        if (!typeof(JToken).IsAssignableFrom(parameter.ParameterType))
        {
            return given.ToObject(parameter.ParameterType);
        }

        // Some clients send a JSON parameter as its text. What looks like a date in it stays as it is.
        if (given.Type == JTokenType.String && parameter.ParameterType != typeof(JValue))
        {
            try
            {
                using var reader = new JsonTextReader(new StringReader((string)given!)) { DateParseHandling = DateParseHandling.None };
                given = JToken.ReadFrom(reader);
            }
            catch (JsonException exception)
            {
                throw new ArgumentException($"Parameter '{parameter.Name}' is not valid JSON: {exception.Message}", exception);
            }
        }

        return parameter.ParameterType.IsInstanceOfType(given) ? given
            : throw new ArgumentException($"Parameter '{parameter.Name}' must be a JSON {(parameter.ParameterType == typeof(JArray) ? "array" : "object")}.");
    }
}
