using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace CapFrameX.Mcp.Protocol
{
    internal class ToolsListResult
    {
        [JsonProperty("tools")]
        public List<ToolDefinition> Tools { get; set; } = new List<ToolDefinition>();
    }

    internal class ToolDefinition
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("inputSchema")]
        public JObject InputSchema { get; set; }

        [JsonProperty("annotations")]
        public ToolAnnotations Annotations { get; set; }
    }

    internal class ToolAnnotations
    {
        [JsonProperty("readOnlyHint")]
        public bool ReadOnlyHint { get; set; }
    }

    internal class ToolsCallParams
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("arguments")]
        public JObject Arguments { get; set; }
    }

    internal class ToolsCallResult
    {
        [JsonProperty("content")]
        public List<ToolContent> Content { get; set; } = new List<ToolContent>();

        [JsonProperty("isError", NullValueHandling = NullValueHandling.Ignore)]
        public bool? IsError { get; set; }
    }

    internal class ToolContent
    {
        [JsonProperty("type")]
        public string Type { get; set; } = "text";

        [JsonProperty("text", NullValueHandling = NullValueHandling.Ignore)]
        public string Text { get; set; }

        [JsonProperty("data", NullValueHandling = NullValueHandling.Ignore)]
        public string Data { get; set; }

        [JsonProperty("mimeType", NullValueHandling = NullValueHandling.Ignore)]
        public string MimeType { get; set; }

        public static ToolContent FromText(string text) => new ToolContent { Text = text };

        public static ToolContent FromBlock(McpToolContentBlock block) => new ToolContent
        {
            Type = block.Type,
            Text = block.Type == "text" ? block.Text ?? string.Empty : block.Text,
            Data = block.Data,
            MimeType = block.MimeType,
        };
    }
}
