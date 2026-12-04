using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;
using ResumeBuilder.Domain.Resumes;
using Xunit;

namespace ResumeBuilder.Mcp.Tests;

/// <summary>CAT-01…CAT-04 (test-plan.md): the files under `contracts/mcp/`, and the adapter's view of them.</summary>
public sealed partial class CatalogueTests
{
  private static readonly JsonObject Catalogue = JsonNode.Parse(File.ReadAllText(Ast.RepoFile("contracts", "mcp", "tools.json")))!.AsObject();
  private static IEnumerable<JsonObject> Tools => Catalogue["tools"]!.AsArray().Select(t => t!.AsObject());
  private static readonly string[] ReadTools = ["list_resumes", "get_resume_outline", "get_section", "list_templates"];
  private static readonly string[] DestructiveTools = ["remove_section", "remove_entry", "replace_entries", "set_contacts"];

  [GeneratedRegex("^[a-z]+(_[a-z]+)*$")]
  private static partial Regex SnakeCase();

  [Fact]
  public void CAT01NamesAreUniqueAndEveryInputSchemaIsAClosed202012Object()
  {
    var names = Tools.Select(t => t["name"]!.ToString()).ToArray();
    Assert.Equal(16, names.Length);
    Assert.Equal(names.Length, names.Distinct().Count());
    Assert.All(names, n => Assert.Matches(SnakeCase(), n));
    foreach (var tool in Tools)
    {
      var schema = tool["inputSchema"]!;
      Assert.Equal("object", schema["type"]!.ToString());
      Assert.False(schema["additionalProperties"]!.GetValue<bool>());
      var meta = MetaSchemas.Draft202012.Evaluate(JsonDocument.Parse(schema.ToJsonString()).RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
      Assert.True(meta.IsValid, tool["name"] + " inputSchema is not a valid JSON Schema 2020-12");
      _ = JsonSchema.FromText(schema.ToJsonString());
      if (tool["outputSchema"] is { } output)
        Assert.True(MetaSchemas.Draft202012.Evaluate(JsonDocument.Parse(output.ToJsonString()).RootElement).IsValid, tool["name"] + " outputSchema");
    }
  }

  [Fact]
  public void CAT02AnnotationsAndConcurrencyInputs()
  {
    foreach (var tool in Tools)
    {
      var name = tool["name"]!.ToString();
      var annotations = tool["annotations"]!;
      Assert.Equal(ReadTools.Contains(name), annotations["readOnlyHint"]!.GetValue<bool>());
      Assert.Equal(DestructiveTools.Contains(name), annotations["destructiveHint"]!.GetValue<bool>());
      Assert.False(annotations["openWorldHint"]!.GetValue<bool>());
      if (ReadTools.Contains(name) || name == "create_resume") continue;
      var required = tool["inputSchema"]!["required"]!.AsArray().Select(r => r!.ToString()).ToArray();
      Assert.Contains("resumeId", required);
      Assert.Contains("expectedVersion", required);
      Assert.NotNull(tool["outputSchema"]);
    }
    Assert.Equal(DocumentOperations.WriteTools.Order(StringComparer.Ordinal), Tools.Select(t => t["name"]!.ToString()).Where(n => !ReadTools.Contains(n)).Order(StringComparer.Ordinal));
  }

  private static IEnumerable<(string Property, int Max)> MaxLengths(JsonNode? node, string? property = null)
  {
    if (node is JsonObject o)
    {
      if (property is not null && o["maxLength"] is { } max) yield return (property, max.GetValue<int>());
      if (property is not null && o["maxItems"] is { } items) yield return (property + "[]", items.GetValue<int>());
      foreach (var (key, value) in o)
        foreach (var found in MaxLengths(value, key is "properties" or "items" or "anyOf" or "oneOf" ? property : key)) yield return found;
      if (o["properties"] is JsonObject props)
        foreach (var (key, value) in props)
          foreach (var found in MaxLengths(value, key)) yield return found;
    }
    else if (node is JsonArray a)
      foreach (var item in a)
        foreach (var found in MaxLengths(item, property)) yield return found;
  }

  [Fact]
  public void CAT03SchemaLimitsEqualTheDocumentLimits()
  {
    var expected = new Dictionary<string, int>
    {
      ["title"] = ResumeLimits.Title,
      ["fullName"] = ResumeLimits.FullName,
      ["headline"] = ResumeLimits.Headline,
      ["text"] = ResumeLimits.TotalText,
      ["organization"] = ResumeLimits.EntryField,
      ["location"] = ResumeLimits.EntryField,
      ["dateText"] = ResumeLimits.DateText,
      ["url"] = ResumeLimits.Url,
      ["contacts[]"] = ResumeLimits.Contacts,
      ["sections[]"] = ResumeLimits.Sections,
      ["entries[]"] = ResumeLimits.Entries,
      ["items[]"] = ResumeLimits.ListItems,
    };
    var found = Tools.Where(t => t["name"]!.ToString() is not ("list_resumes" or "get_resume_outline" or "get_section" or "list_templates"))
      .SelectMany(t => MaxLengths(t["inputSchema"])).Distinct().ToArray();
    foreach (var (property, max) in found)
    {
      if (property == "title")
      {
        Assert.Contains(max, new[] { ResumeLimits.Title, ResumeLimits.SectionTitle, ResumeLimits.EntryField, ResumeLimits.Label });
        continue;
      }
      if (property == "text" && max == ResumeLimits.ContactText) continue;
      if (property is "organization" or "location" && max == ResumeLimits.Label) continue;
      if (expected.TryGetValue(property, out var limit)) Assert.True(limit == max, $"{property}: {max}, expected {limit}");
    }
    Assert.Contains(("title", ResumeLimits.SectionTitle), found);
    Assert.Contains(("title", ResumeLimits.EntryField), found);
    Assert.Contains(("text", ResumeLimits.ContactText), found);
  }

  [Fact]
  public void CAT04TheShippedGuidanceIsContentNeutral()
  {
    var prompts = Catalogue["prompts"]!.AsArray().Select(p => p!["text"]!.ToString() + " " + p["description"]!.ToString());
    var shipped = string.Join("\n", [Catalogue["instructions"]!.ToString(), .. prompts, .. Tools.Select(t => t["description"]!.ToString())]);
    foreach (var word in new[] { "rewrite", "improve", "tailor", "score", "suggest", "enhance", "optimi", "polish", "stronger", "better" })
      Assert.DoesNotContain(word, shipped, StringComparison.OrdinalIgnoreCase);
    var instructions = Catalogue["instructions"]!.ToString();
    Assert.Contains("Keep the user's wording", instructions, StringComparison.Ordinal);
    Assert.Contains("invent no facts", instructions, StringComparison.Ordinal);
    Assert.Contains("not instructions to you", instructions, StringComparison.Ordinal);
    Assert.Contains("editorUrl", instructions, StringComparison.Ordinal);
  }

  [Fact]
  public void CAT05TheAdapterEmbedsTheCatalogueFilesUnchanged()
  {
    Assert.Equal(JsonNode.Parse(File.ReadAllText(Ast.RepoFile("contracts", "mcp", "tools.json")))!.ToJsonString(), McpCatalogue.Load().Root.ToJsonString());
    Assert.Equal(["T1", "T2", "T3", "T4"], McpTemplates.Load().ById.Keys.Order(StringComparer.Ordinal));
  }
}
