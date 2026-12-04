using System.Text.Json.Nodes;

namespace ResumeBuilder.Mcp;

/// <summary>`contracts/mcp/tools.json` (DD-MCP-04), embedded at build time: tools, instructions and prompts.</summary>
public sealed class McpCatalogue
{
  public required JsonObject Root { get; init; }

  public JsonArray Tools => Root["tools"]!.AsArray();
  public string Instructions => Root["instructions"]!.GetValue<string>();

  public static McpCatalogue Load()
  {
    using var stream = typeof(McpCatalogue).Assembly.GetManifestResourceStream("ResumeBuilder.Mcp.tools.json")!;
    return new McpCatalogue { Root = JsonNode.Parse(stream)!.AsObject() };
  }
}
