using System.Globalization;
using System.Text.Json.Nodes;
using ResumeBuilder.Domain.Resumes;

namespace ResumeBuilder.Mcp;

/// <summary>What the read tools return (tool-catalogue.md). Texts are in the Markdown subset, so a read-then-write round trip is lossless.</summary>
public static class Projections
{
  private const int PreviewLength = 200;
  private const int FirstItems = 5;

  public static JsonObject Outline(long version, ResumeDocument document)
  {
    ArgumentNullException.ThrowIfNull(document);
    return new JsonObject
    {
      ["version"] = version,
      ["title"] = document.Title,
      ["templateId"] = document.TemplateId,
      ["accentPreset"] = document.AccentPreset,
      ["language"] = document.Language,
      ["header"] = new JsonObject
      {
        ["fullName"] = document.Header.FullName,
        ["headline"] = document.Header.Headline,
        ["showPhoto"] = document.Header.ShowPhoto,
        ["contacts"] = new JsonArray([.. document.Header.Contacts.Select(c => (JsonNode)new JsonObject { ["contactId"] = c.Id, ["kind"] = c.Kind, ["text"] = c.Text, ["url"] = c.Url })]),
      },
      ["sections"] = new JsonArray([.. document.Sections.Select(s => (JsonNode)new JsonObject
      {
        ["sectionId"] = s.Id,
        ["type"] = Type(s),
        ["title"] = s.Title,
        ["hidden"] = s.Hidden,
        ["placement"] = s.Placement,
        ["summary"] = Summary(s),
      })]),
    };
  }

  public static JsonObject Section(ResumeSection section)
  {
    ArgumentNullException.ThrowIfNull(section);
    var result = new JsonObject
    {
      ["sectionId"] = section.Id,
      ["type"] = Type(section),
      ["title"] = section.Title,
      ["hidden"] = section.Hidden,
      ["placement"] = section.Placement,
      ["listColumns"] = section.ListColumns,
    };
    switch (section)
    {
      case TextSection t: result["text"] = McpMarkdown.Write(t.Body); break;
      case InlineSection i: result["text"] = McpMarkdown.WriteLine(i.Body.Inlines); break;
      case ListSection l: result["items"] = new JsonArray([.. l.Items.Select(item => (JsonNode)new JsonObject { ["itemId"] = item.Id, ["text"] = McpMarkdown.WriteLine(item.Text) })]); break;
      case EntriesSection e:
        result["labels"] = e.Labels is { } labels ? new JsonObject { ["title"] = labels.Title, ["organization"] = labels.Organization, ["location"] = labels.Location } : null;
        result["entries"] = new JsonArray([.. e.Entries.Select(entry => (JsonNode)new JsonObject
        {
          ["entryId"] = entry.Id,
          ["title"] = entry.Title,
          ["organization"] = entry.Organization,
          ["location"] = entry.Location,
          ["start"] = Date(entry.Start),
          ["end"] = Date(entry.End),
          ["dateText"] = entry.DateText,
          ["description"] = McpMarkdown.Write(entry.Description),
          ["pageBreakBefore"] = entry.PageBreakBefore,
        })]);
        break;
    }
    return result;
  }

  private static string Type(ResumeSection section) => section switch
  {
    TextSection => "text",
    InlineSection => "inline",
    ListSection => "list",
    _ => "entries",
  };

  private static JsonObject Summary(ResumeSection section) => section switch
  {
    TextSection t => new JsonObject { ["preview"] = Preview(McpMarkdown.Write(t.Body)) },
    InlineSection i => new JsonObject { ["preview"] = Preview(McpMarkdown.WriteLine(i.Body.Inlines)) },
    ListSection l => new JsonObject { ["itemCount"] = l.Items.Count, ["firstItems"] = new JsonArray([.. l.Items.Take(FirstItems).Select(item => (JsonNode)McpMarkdown.WriteLine(item.Text))]) },
    EntriesSection e => new JsonObject
    {
      ["entries"] = new JsonArray([.. e.Entries.Select(entry => (JsonNode)new JsonObject
      {
        ["entryId"] = entry.Id,
        ["title"] = entry.Title,
        ["organization"] = entry.Organization,
        ["start"] = Date(entry.Start),
        ["end"] = Date(entry.End),
        ["dateText"] = entry.DateText,
      })]),
    },
    _ => [],
  };

  private static string Preview(string text)
  {
    var info = new StringInfo(text);
    return info.LengthInTextElements <= PreviewLength ? text : info.SubstringByTextElements(0, PreviewLength) + "…";
  }

  private static JsonNode? Date(EndDate? date) => date switch
  {
    PresentDate => "present",
    PartialDate d => new JsonObject { ["year"] = d.Year, ["month"] = d.Month },
    _ => null,
  };
}
