using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ResumeBuilder.Application.Resumes;
using ResumeBuilder.Domain.Resumes;

namespace ResumeBuilder.Mcp;

public sealed record CreatedId(string Kind, string Id, string? SectionId = null);

/// <summary>What a write tool did: the new document, the IDs it made, and the fingerprint keys it targets (DD-MCP-29).</summary>
public sealed record DocumentChange(ResumeDocument Document, IReadOnlyList<CreatedId> Created, IReadOnlyList<string> Targets);

/// <summary>
/// ADR-056 §4: each write tool as a pure function over the document. The adapter makes every ID and fills every
/// default; the model only names existing IDs. Throws <see cref="ToolException"/> with a path in tool terms.
/// </summary>
public static class DocumentOperations
{
  public static readonly IReadOnlySet<string> WriteTools = new HashSet<string>(StringComparer.Ordinal)
  {
    "create_resume", "update_header", "set_contacts", "add_section", "update_section", "remove_section", "move_section",
    "add_entry", "update_entry", "remove_entry", "move_entry", "replace_entries",
  };

  private static readonly string[] ContentFields = ["text", "items", "labels", "entries"];

  // ---------------------------------------------------------------- create

  /// <summary>`create_resume`: a whole document with the template's defaults (DD-MCP-08).</summary>
  public static DocumentChange Create(JsonElement arguments, McpTemplates templates, Func<Guid> newId)
  {
    ArgumentNullException.ThrowIfNull(templates);
    var created = new List<CreatedId>();
    var templateId = Str(arguments, "templateId") ?? "";
    if (!templates.ById.TryGetValue(templateId, out var template)) throw new ToolException(ToolError.Validation("templateId", "one of T1, T2, T3, T4"));
    var d = template.Defaults;
    var header = Obj(arguments, "header");
    var contacts = new List<ContactItem>();
    if (header is { } h && Arr(h, "contacts", "header.") is { } list)
      foreach (var (contact, index) in list.Select((c, i) => (c, i))) contacts.Add(Contact(contact, $"header.contacts[{index}].", null, newId, created));
    var sections = new List<ResumeSection>();
    if (Arr(arguments, "sections") is { } items)
      foreach (var (section, index) in items.Select((s, i) => (s, i))) sections.Add(Section(section, $"sections[{index}].", newId, created));
    var document = new ResumeDocument(
      Str(arguments, "title") ?? "",
      templateId,
      Int(arguments, "accentPreset") ?? d.AccentPreset,
      Str(arguments, "language") ?? "en",
      Str(arguments, "dateFormat") ?? templates.DateFormat,
      new LayoutSettings(d.FontPreset, d.SectionSpacing, d.EntrySpacing, d.LineSpacing, d.PageSize, new PageMargins(d.Margin, d.Margin, d.Margin, d.Margin), null),
      new ResumeHeader(header is { } hh ? Str(hh, "fullName", "header.") ?? "" : "", header is { } h2 ? Str(h2, "headline", "header.") ?? "" : "", templates.ShowPhoto, contacts),
      sections);
    return new DocumentChange(document, created, []);
  }

  // ---------------------------------------------------------------- the other write tools

  /// <summary>Every other write tool, applied to <paramref name="document"/>.</summary>
  public static DocumentChange Apply(string tool, ResumeDocument document, JsonElement arguments, Func<Guid> newId)
  {
    ArgumentNullException.ThrowIfNull(document);
    var created = new List<CreatedId>();
    switch (tool)
    {
      case "update_header":
        {
          var header = document.Header;
          var targets = new List<string>();
          if (Has(arguments, "fullName")) { header = header with { FullName = Str(arguments, "fullName") ?? "" }; targets.Add("header.fullName"); }
          if (Has(arguments, "headline")) { header = header with { Headline = Str(arguments, "headline") ?? "" }; targets.Add("header.headline"); }
          if (Bool(arguments, "showPhoto") is { } showPhoto) { header = header with { ShowPhoto = showPhoto }; targets.Add("header.showPhoto"); }
          return new DocumentChange(document with { Header = header }, created, targets);
        }
      case "set_contacts":
        {
          var contacts = (Arr(arguments, "contacts") ?? []).Select((c, i) => Contact(c, $"contacts[{i}].", document.Header.Contacts, newId, created)).ToArray();
          return new DocumentChange(document with { Header = document.Header with { Contacts = contacts } }, created, ["header.contacts"]);
        }
      case "add_section":
        {
          var section = Section(arguments, "", newId, created);
          var position = Position(arguments, document.Sections.Count, inclusive: true) ?? document.Sections.Count;
          var sections = document.Sections.ToList();
          sections.Insert(position, section);
          return new DocumentChange(document with { Sections = sections }, created, ["sections.order"]);
        }
      case "update_section":
        {
          var (index, section) = FindSection(document, arguments);
          if (Has(arguments, "title")) section = section with { Title = Str(arguments, "title") ?? "" };
          if (Bool(arguments, "hidden") is { } hidden) section = section with { Hidden = hidden };
          if (Has(arguments, "placement")) section = section with { Placement = Str(arguments, "placement", nullable: true) };
          if (Has(arguments, "text"))
          {
            var text = Str(arguments, "text") ?? "";
            section = section switch
            {
              TextSection t => t with { Body = McpMarkdown.ParseBlocks(text) },
              InlineSection i => i with { Body = new ParagraphBlock(McpMarkdown.ParseLine(text, "text")) },
              _ => throw new ToolException(ToolError.Validation("text", "only text and inline sections take text")),
            };
          }
          if (Has(arguments, "items"))
          {
            if (section is not ListSection list) throw new ToolException(ToolError.Validation("items", "only list sections take items"));
            section = list with { Items = Items(arguments, "", section.Id, newId, created) };
          }
          return new DocumentChange(Replace(document, index, section), created, [$"section:{section.Id}"]);
        }
      case "remove_section":
        {
          var (index, section) = FindSection(document, arguments);
          var sections = document.Sections.ToList();
          sections.RemoveAt(index);
          return new DocumentChange(document with { Sections = sections }, created, ["sections.order", $"section:{section.Id}"]);
        }
      case "move_section":
        {
          var (index, section) = FindSection(document, arguments);
          var position = Position(arguments, document.Sections.Count, inclusive: false) ?? throw new ToolException(ToolError.Validation("position", "required"));
          var sections = document.Sections.ToList();
          sections.RemoveAt(index);
          sections.Insert(position, section);
          return new DocumentChange(document with { Sections = sections }, created, ["sections.order"]);
        }
      case "add_entry":
        {
          var (index, section) = FindEntries(document, arguments);
          var entry = Entry(Obj(arguments, "entry") ?? throw WrongType("entry", "an object"), "entry.", newId);
          created.Add(new CreatedId("entry", entry.Id, section.Id));
          var entries = section.Entries.ToList();
          entries.Insert(Position(arguments, entries.Count, inclusive: true) ?? entries.Count, entry);
          return new DocumentChange(Replace(document, index, section with { Entries = entries }), created, [$"section:{section.Id}"]);
        }
      case "update_entry":
        {
          var (index, section) = FindEntries(document, arguments);
          var (at, entry) = FindEntry(section, arguments);
          if (Has(arguments, "title")) entry = entry with { Title = Str(arguments, "title") ?? "" };
          if (Has(arguments, "organization")) entry = entry with { Organization = Str(arguments, "organization") ?? "" };
          if (Has(arguments, "location")) entry = entry with { Location = Str(arguments, "location") ?? "" };
          if (Has(arguments, "start")) entry = entry with { Start = Start(arguments.GetProperty("start"), "start") };
          if (Has(arguments, "end")) entry = entry with { End = End(arguments.GetProperty("end"), "end") };
          if (Has(arguments, "dateText")) entry = entry with { DateText = Str(arguments, "dateText") ?? "" };
          if (Has(arguments, "description")) entry = entry with { Description = McpMarkdown.ParseBlocks(Str(arguments, "description") ?? "") };
          if (Bool(arguments, "pageBreakBefore") is { } pageBreak) entry = entry with { PageBreakBefore = pageBreak };
          var entries = section.Entries.ToList();
          entries[at] = entry;
          return new DocumentChange(Replace(document, index, section with { Entries = entries }), created, [$"entry:{entry.Id}"]);
        }
      case "remove_entry":
        {
          var (index, section) = FindEntries(document, arguments);
          var (at, _) = FindEntry(section, arguments);
          var entries = section.Entries.ToList();
          entries.RemoveAt(at);
          return new DocumentChange(Replace(document, index, section with { Entries = entries }), created, [$"section:{section.Id}"]);
        }
      case "move_entry":
        {
          var (index, section) = FindEntries(document, arguments);
          var (at, entry) = FindEntry(section, arguments);
          var position = Position(arguments, section.Entries.Count, inclusive: false) ?? throw new ToolException(ToolError.Validation("position", "required"));
          var entries = section.Entries.ToList();
          entries.RemoveAt(at);
          entries.Insert(position, entry);
          return new DocumentChange(Replace(document, index, section with { Entries = entries }), created, [$"section:{section.Id}"]);
        }
      case "replace_entries":
        {
          var (index, section) = FindEntries(document, arguments);
          var entries = (Arr(arguments, "entries") ?? []).Select((e, i) => Entry(e, $"entries[{i}].", newId)).ToArray();
          created.AddRange(entries.Select(e => new CreatedId("entry", e.Id, section.Id)));
          return new DocumentChange(Replace(document, index, section with { Entries = entries }), created, [$"section:{section.Id}"]);
        }
      default:
        throw new ArgumentOutOfRangeException(nameof(tool), tool, "Not a write tool");
    }
  }

  // ---------------------------------------------------------------- builders

  private static ResumeSection Section(JsonElement value, string prefix, Func<Guid> newId, List<CreatedId> created)
  {
    var type = Str(value, "type", prefix);
    var allowed = type switch { "text" or "inline" => ["text"], "list" => ["items"], "entries" => new[] { "labels", "entries" }, _ => null }
      ?? throw new ToolException(ToolError.Validation(prefix + "type", "one of text, inline, list, entries"));
    foreach (var field in ContentFields)
      if (Has(value, field) && !allowed.Contains(field)) throw new ToolException(ToolError.Validation(prefix + field, $"a {type} section does not take {field}"));
    var id = newId().ToString();
    created.Add(new CreatedId("section", id));
    var title = Str(value, "title", prefix) ?? "";
    var placement = Str(value, "placement", prefix, nullable: true);
    var text = Str(value, "text", prefix) ?? "";
    return type switch
    {
      "text" => new TextSection(id, title, false, null, placement, McpMarkdown.ParseBlocks(text)),
      "inline" => new InlineSection(id, title, false, null, placement, new ParagraphBlock(McpMarkdown.ParseLine(text, prefix + "text"))),
      "list" => new ListSection(id, title, false, null, placement, Items(value, prefix, id, newId, created)),
      _ => EntriesSection(value, prefix, id, title, placement, newId, created),
    };
  }

  private static EntriesSection EntriesSection(JsonElement value, string prefix, string id, string title, string? placement, Func<Guid> newId, List<CreatedId> created)
  {
    EntryLabels? labels = Obj(value, "labels", prefix, nullable: true) is { } l ? new EntryLabels(Str(l, "title", prefix + "labels.", nullable: true), Str(l, "organization", prefix + "labels.", nullable: true), Str(l, "location", prefix + "labels.", nullable: true)) : null;
    var entries = (Arr(value, "entries", prefix) ?? []).Select((e, i) => Entry(e, $"{prefix}entries[{i}].", newId)).ToArray();
    created.AddRange(entries.Select(e => new CreatedId("entry", e.Id, id)));
    return new EntriesSection(id, title, false, null, placement, labels, entries);
  }

  private static ResumeListItem[] Items(JsonElement value, string prefix, string sectionId, Func<Guid> newId, List<CreatedId> created) =>
    [.. (Arr(value, "items", prefix) ?? []).Select((item, i) =>
    {
      var text = item.ValueKind == JsonValueKind.String ? item.GetString()! : throw WrongType($"{prefix}items[{i}]", "a string");
      var made = new ResumeListItem(newId().ToString(), McpMarkdown.ParseLine(text, $"{prefix}items[{i}]"));
      created.Add(new CreatedId("item", made.Id, sectionId));
      return made;
    })];

  private static ResumeEntry Entry(JsonElement value, string prefix, Func<Guid> newId) => value.ValueKind != JsonValueKind.Object ? throw WrongType(prefix.TrimEnd('.'), "an object") : new(
    newId().ToString(),
    Str(value, "title", prefix) ?? "",
    Str(value, "organization", prefix) ?? "",
    Str(value, "location", prefix) ?? "",
    value.TryGetProperty("start", out var start) ? Start(start, prefix + "start") : null,
    value.TryGetProperty("end", out var end) ? End(end, prefix + "end") : null,
    Str(value, "dateText", prefix) ?? "",
    McpMarkdown.ParseBlocks(Str(value, "description", prefix) ?? ""),
    false);

  private static ContactItem Contact(JsonElement value, string prefix, IReadOnlyList<ContactItem>? existing, Func<Guid> newId, List<CreatedId> created)
  {
    if (value.ValueKind != JsonValueKind.Object) throw WrongType(prefix.TrimEnd('.'), "an object");
    string id;
    if (Str(value, "contactId", prefix) is { } keep)
    {
      if (existing?.Any(c => string.Equals(c.Id, keep, StringComparison.OrdinalIgnoreCase)) != true) throw new ToolException(ToolError.NotFound("contact"));
      id = existing.First(c => string.Equals(c.Id, keep, StringComparison.OrdinalIgnoreCase)).Id;
    }
    else
    {
      id = newId().ToString();
      created.Add(new CreatedId("contact", id));
    }
    return new ContactItem(id, Str(value, "text", prefix) ?? "", Str(value, "url", prefix, nullable: true), Str(value, "kind", prefix) ?? "other");
  }

  private static PartialDate? Start(JsonElement value, string path) => value.ValueKind switch
  {
    JsonValueKind.Null => null,
    JsonValueKind.Object => Date(value, path),
    _ => throw new ToolException(ToolError.Validation(path, "a date { year, month } or null")),
  };

  private static EndDate? End(JsonElement value, string path) => value.ValueKind switch
  {
    JsonValueKind.Null => null,
    JsonValueKind.String when value.GetString() == "present" => new PresentDate(),
    JsonValueKind.Object => Date(value, path),
    _ => throw new ToolException(ToolError.Validation(path, "a date { year, month }, \"present\" or null")),
  };

  private static PartialDate Date(JsonElement value, string path)
  {
    if (!value.TryGetProperty("year", out var year) || year.ValueKind != JsonValueKind.Number || !year.TryGetInt32(out var y))
      throw new ToolException(ToolError.Validation(path + ".year", "a year 1900–2100"));
    return new PartialDate(y, Int(value, "month", path + ".", nullable: true));
  }

  // ---------------------------------------------------------------- lookups

  private static (int Index, ResumeSection Section) FindSection(ResumeDocument document, JsonElement arguments)
  {
    var id = Str(arguments, "sectionId");
    for (var i = 0; i < document.Sections.Count; i++)
      if (string.Equals(document.Sections[i].Id, id, StringComparison.OrdinalIgnoreCase)) return (i, document.Sections[i]);
    throw new ToolException(ToolError.NotFound("section"));
  }

  private static (int Index, EntriesSection Section) FindEntries(ResumeDocument document, JsonElement arguments)
  {
    var (index, section) = FindSection(document, arguments);
    return section is EntriesSection entries ? (index, entries) : throw new ToolException(ToolError.Validation("sectionId", "not an entries section"));
  }

  private static (int Index, ResumeEntry Entry) FindEntry(EntriesSection section, JsonElement arguments)
  {
    var id = Str(arguments, "entryId");
    for (var i = 0; i < section.Entries.Count; i++)
      if (string.Equals(section.Entries[i].Id, id, StringComparison.OrdinalIgnoreCase)) return (i, section.Entries[i]);
    throw new ToolException(ToolError.NotFound("entry"));
  }

  private static int? Position(JsonElement arguments, int count, bool inclusive)
  {
    if (Int(arguments, "position") is not { } position) return null;
    var maximum = inclusive ? count : count - 1;
    return position >= 0 && position <= maximum ? position : throw new ToolException(ToolError.Validation("position", $"0 to {maximum}, got {position}"));
  }

  private static ResumeDocument Replace(ResumeDocument document, int index, ResumeSection section)
  {
    var sections = document.Sections.ToList();
    sections[index] = section;
    return document with { Sections = sections };
  }

  // ---------------------------------------------------------------- JSON helpers

  // Review R1: the advertised input schema is not enforced by the SDK, so every read checks the JSON type and names the
  // argument; a value of the wrong type is a validation error, never a silent default.
  private static ToolException WrongType(string path, string expected) => new(ToolError.Validation(path, $"must be {expected}"));
  private static bool Has(JsonElement value, string name) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out _);
  /// <summary>Absent → false. Explicit null → false where the schema allows null, otherwise a validation error (review D1).</summary>
  private static bool Present(JsonElement value, string name, string path, bool nullable, string expected, out JsonElement found)
  {
    found = default;
    if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out found)) return false;
    if (found.ValueKind != JsonValueKind.Null) return true;
    return nullable ? false : throw WrongType(path, expected + ", not null");
  }
  private static string? Str(JsonElement value, string name, string prefix = "", bool nullable = false) =>
    !Present(value, name, prefix + name, nullable, "a string", out var v) ? null : v.ValueKind == JsonValueKind.String ? v.GetString() : throw WrongType(prefix + name, "a string");
  private static bool? Bool(JsonElement value, string name, string prefix = "") =>
    !Present(value, name, prefix + name, false, "true or false", out var v) ? null : v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw WrongType(prefix + name, "true or false");
  private static int? Int(JsonElement value, string name, string prefix = "", bool nullable = false) =>
    !Present(value, name, prefix + name, nullable, "an integer", out var v) ? null : v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : throw WrongType(prefix + name, "an integer");
  private static JsonElement? Obj(JsonElement value, string name, string prefix = "", bool nullable = false) =>
    !Present(value, name, prefix + name, nullable, "an object", out var v) ? null : v.ValueKind == JsonValueKind.Object ? v : throw WrongType(prefix + name, "an object");
  private static JsonElement[]? Arr(JsonElement value, string name, string prefix = "") =>
    !Present(value, name, prefix + name, false, "an array", out var v) ? null : v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray()] : throw WrongType(prefix + name, "an array");

  // ---------------------------------------------------------------- validation

  /// <summary>
  /// The contract's own rules over the built document: the document is written as the contract's JSON and read back by
  /// the same reader the HTTP endpoints use, then R-4 and R-12. The first issue becomes a tool error whose path is in
  /// tool terms and whose message names the limit and the actual size, never the value.
  /// </summary>
  public static ToolError? Validate(ResumeDocument document)
  {
    ArgumentNullException.ThrowIfNull(document);
    var json = ResumeDocumentWriter.ToJson(document);
    using var parsed = JsonDocument.Parse(json);
    var read = ResumeDocumentReader.Read(parsed.RootElement);
    var issues = read.Issues.Count > 0 ? read.Issues : ResumeDocumentRules.Validate(document);
    var issue = issues.Count > 0 ? issues[0] : null;
    if (issue is null) return null;
    var node = JsonNode.Parse(json);
    var path = ToolPath(issue.JsonPointer);
    return ToolError.Validation(path, Message(issue, node));
  }

  private static string Message(DocumentIssue issue, JsonNode? root)
  {
    var at = Navigate(root, issue.JsonPointer);
    return issue.Code switch
    {
      "max_length" => $"at most {MaxLength(issue.JsonPointer)} characters, got {(at is JsonValue v && v.TryGetValue<string>(out var s) ? ResumeDocumentRules.CodePoints(s) : 0)}",
      "max_items" => $"at most {MaxItems(issue.JsonPointer)} items, got {(at as JsonArray)?.Count ?? 0}",
      "min_length" => "must not be empty",
      "resume_text_limit_exceeded" => $"the resume's text is over {ResumeLimits.TotalText.ToString(CultureInfo.InvariantCulture)} characters in total (R-12)",
      "pattern" => "not a valid value (for a URL: https, http, mailto or tel, without spaces)",
      _ => $"not a valid value ({issue.Code})",
    };
  }

  private static JsonNode? Navigate(JsonNode? node, string pointer)
  {
    foreach (var segment in pointer.Split('/', StringSplitOptions.RemoveEmptyEntries))
    {
      node = node switch
      {
        JsonObject o => o[segment],
        JsonArray a when int.TryParse(segment, CultureInfo.InvariantCulture, out var i) && i < a.Count => a[i],
        _ => null,
      };
    }
    return node;
  }

  private static int MaxLength(string pointer)
  {
    var segments = pointer.Split('/', StringSplitOptions.RemoveEmptyEntries);
    var last = segments.Length > 0 ? segments[^1] : "";
    var parent = segments.Length > 1 ? segments[^2] : "";
    if (segments.Contains("labels")) return ResumeLimits.Label;
    if (last == "url") return ResumeLimits.Url;
    if (segments.Contains("entries")) return last == "dateText" ? ResumeLimits.DateText : ResumeLimits.EntryField;
    return (last, parent) switch
    {
      ("fullName", _) => ResumeLimits.FullName,
      ("headline", _) => ResumeLimits.Headline,
      ("text", _) when segments.Contains("contacts") => ResumeLimits.ContactText,
      ("title", _) when segments.Length == 1 => ResumeLimits.Title,
      ("title", _) => ResumeLimits.SectionTitle,
      _ => ResumeLimits.TotalText,
    };
  }

  private static int MaxItems(string pointer) => pointer.Split('/').LastOrDefault() switch
  {
    "contacts" => ResumeLimits.Contacts,
    "entries" => ResumeLimits.Entries,
    "items" => ResumeLimits.ListItems,
    _ => ResumeLimits.Sections,
  };

  /// <summary>`/sections/1/content/entries/2/title` → `sections[1].entries[2].title`; rich text stops at its field.</summary>
  public static string ToolPath(string jsonPointer)
  {
    ArgumentNullException.ThrowIfNull(jsonPointer);
    var segments = jsonPointer.Split('/', StringSplitOptions.RemoveEmptyEntries);
    if (segments.Length == 0) return "resume";
    var path = new System.Text.StringBuilder();
    for (var i = 0; i < segments.Length; i++)
    {
      var segment = segments[i];
      if (segment == "content") continue;
      if (int.TryParse(segment, CultureInfo.InvariantCulture, out var index)) { path.Append('[').Append(index).Append(']'); if (i > 0 && segments[i - 1] == "items") break; continue; }
      if (segment is "body" or "inlines") { path.Append(path.Length > 0 ? "." : "").Append("text"); break; }
      if (segment == "description") { path.Append('.').Append("description"); break; }
      path.Append(path.Length > 0 ? "." : "").Append(segment);
    }
    return path.ToString();
  }
}
