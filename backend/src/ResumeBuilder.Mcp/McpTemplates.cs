using System.Text.Json;

namespace ResumeBuilder.Mcp;

public sealed record TemplateDefaults(string FontPreset, int SectionSpacing, int EntrySpacing, int LineSpacing, string PageSize, double Margin, int AccentPreset);

public sealed record McpTemplate(string TemplateId, string Name, TemplateDefaults Defaults);

/// <summary>`contracts/mcp/templates.json` (DD-MCP-09), embedded at build time.</summary>
public sealed class McpTemplates
{
  public required JsonElement Root { get; init; }
  public required IReadOnlyDictionary<string, McpTemplate> ById { get; init; }
  /// <summary>`newResumeDefaults`: the editor's blank resume (DD-MCP-08); a frontend test keeps them equal.</summary>
  public required string DateFormat { get; init; }
  public required bool ShowPhoto { get; init; }

  public static McpTemplates Load()
  {
    using var stream = typeof(McpTemplates).Assembly.GetManifestResourceStream("ResumeBuilder.Mcp.templates.json")!;
    var root = JsonDocument.Parse(stream).RootElement.Clone();
    var byId = new Dictionary<string, McpTemplate>(StringComparer.Ordinal);
    foreach (var t in root.GetProperty("templates").EnumerateArray())
    {
      var d = t.GetProperty("defaults");
      byId[t.GetProperty("templateId").GetString()!] = new McpTemplate(t.GetProperty("templateId").GetString()!, t.GetProperty("name").GetString()!,
        new TemplateDefaults(d.GetProperty("fontPreset").GetString()!, d.GetProperty("sectionSpacing").GetInt32(), d.GetProperty("entrySpacing").GetInt32(),
          d.GetProperty("lineSpacing").GetInt32(), d.GetProperty("pageSize").GetString()!, d.GetProperty("margin").GetDouble(), d.GetProperty("accentPreset").GetInt32()));
    }
    var defaults = root.GetProperty("newResumeDefaults");
    return new McpTemplates { Root = root, ById = byId, DateFormat = defaults.GetProperty("dateFormat").GetString()!, ShowPhoto = defaults.GetProperty("showPhoto").GetBoolean() };
  }
}
