#nullable enable

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CapFrameX.Service.Mcp.Tools;

/// <summary>An answer in the form of the API, for the tools that hand on what the service says itself.</summary>
internal static class Answer
{
    // Written for a reader, not for a page: "·" and "°C" stay what they are.
    private static readonly JsonSerializerOptions Form = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The answer as text.</summary>
    public static string Of<T>(T value) => JsonSerializer.Serialize(value, Form);

    /// <summary>A settings patch from what a client sent.</summary>
    /// <exception cref="ArgumentException">It is none.</exception>
    public static T Read<T>(string json, string parameter)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions(Form) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow })
                ?? throw new ArgumentException($"'{parameter}' is empty.");
        }
        catch (JsonException exception)
        {
            throw new ArgumentException($"'{parameter}' is not understood: {exception.Message}", exception);
        }
    }
}
