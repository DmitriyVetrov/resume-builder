using System.Text.Json.Nodes;
using ResumeBuilder.Domain.Resumes;

namespace ResumeBuilder.Mcp.Tests;

/// <summary>Builders and a structural JSON form of the rich-text AST (records with lists compare by reference).</summary>
internal static class Ast
{
  public static TextRun T(string value, bool b = false, bool i = false, bool u = false) => new(value, b, i, u);
  public static LinkInline L(string url, params TextRun[] children) => new(url, children);
  public static readonly LineBreakInline BR = new();
  public static ParagraphBlock P(params RichInline[] inlines) => new(inlines);
  public static BulletListBlock UL(params RichInline[][] items) => new(items);
  public static IReadOnlyList<RichBlock> Blocks(params RichBlock[] blocks) => blocks;

  public static string Json(IReadOnlyList<RichBlock> blocks) => new JsonArray([.. blocks.Select(Block)]).ToJsonString();
  public static string Json(IReadOnlyList<RichInline> inlines) => Inlines(inlines).ToJsonString();

  private static JsonNode Block(RichBlock block) => block switch
  {
    ParagraphBlock p => new JsonObject { ["kind"] = "paragraph", ["inlines"] = Inlines(p.Inlines) },
    BulletListBlock l => new JsonObject { ["kind"] = "bulletList", ["items"] = new JsonArray([.. l.Items.Select(i => (JsonNode)Inlines(i))]) },
    _ => throw new ArgumentOutOfRangeException(nameof(block)),
  };

  private static JsonArray Inlines(IReadOnlyList<RichInline> inlines) => new([.. inlines.Select(Inline)]);

  private static JsonNode Inline(RichInline inline) => inline switch
  {
    TextRun t => new JsonObject { ["kind"] = "text", ["value"] = t.Value, ["bold"] = t.Bold, ["italic"] = t.Italic, ["underline"] = t.Underline },
    LinkInline l => new JsonObject { ["kind"] = "link", ["url"] = l.Url, ["children"] = new JsonArray([.. l.Children.Select(Inline)]) },
    LineBreakInline => new JsonObject { ["kind"] = "lineBreak" },
    _ => throw new ArgumentOutOfRangeException(nameof(inline)),
  };

  /// <summary>The contract's JSON rich text (as in `tests/fixtures/rich-text/corpus.json`) to the domain AST.</summary>
  public static IReadOnlyList<RichBlock> FromJson(JsonArray blocks) => [.. blocks.Select(b => b!["kind"]!.ToString() == "paragraph"
    ? (RichBlock)new ParagraphBlock(InlinesFromJson(b["inlines"]!.AsArray()))
    : new BulletListBlock([.. b["items"]!.AsArray().Select(i => InlinesFromJson(i!.AsArray()))]))];

  public static IReadOnlyList<RichInline> InlinesFromJson(JsonArray inlines) => [.. inlines.Select(i => i!["kind"]!.ToString() switch
  {
    "text" => (RichInline)Run(i),
    "link" => new LinkInline(i["url"]!.ToString(), [.. i["children"]!.AsArray().Select(c => Run(c!))]),
    _ => new LineBreakInline(),
  })];

  private static TextRun Run(JsonNode n) => new(n["value"]!.ToString(), n["bold"]!.GetValue<bool>(), n["italic"]!.GetValue<bool>(), n["underline"]!.GetValue<bool>());

  public static string RepoFile(params string[] parts)
  {
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CLAUDE.md"))) directory = directory.Parent;
    return Path.Combine([directory!.FullName, .. parts]);
  }
}
