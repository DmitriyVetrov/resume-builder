using System.Text;
using ResumeBuilder.Domain.Resumes;

namespace ResumeBuilder.Mcp;

/// <summary>
/// DD-MCP-05, DD-MCP-34: the strict Markdown subset ↔ the contract's rich-text AST. A hand-written tokenizer, never
/// through HTML: `**`, `*` and `&lt;u&gt;…&lt;/u&gt;` are toggles paired per block, `[text](url)` is a link only for a
/// safe URL, a trailing backslash is a line break, `&amp;nbsp;` alone is an empty paragraph; anything else is text.
/// </summary>
public static class McpMarkdown
{
  private const string EmptyParagraph = "&nbsp;";

  // ---------------------------------------------------------------- parse

  /// <summary>Paragraphs and one-level bullet lists (text sections, entry descriptions).</summary>
  public static IReadOnlyList<RichBlock> ParseBlocks(string markdown)
  {
    ArgumentNullException.ThrowIfNull(markdown);
    var blocks = new List<RichBlock>();
    string? paragraph = null;
    List<string>? items = null;
    var continues = false;

    void Close()
    {
      if (paragraph is not null) blocks.Add(new ParagraphBlock(paragraph == EmptyParagraph ? [] : ParseInlines(paragraph)));
      if (items is not null)
      {
        var parsed = items.Select(ParseInlines).ToArray();
        if (blocks.Count > 0 && blocks[^1] is BulletListBlock previous) blocks[^1] = new BulletListBlock([.. previous.Items, .. parsed]);
        else blocks.Add(new BulletListBlock(parsed));
      }
      paragraph = null;
      items = null;
    }

    foreach (var line in Lines(markdown))
    {
      if (line.Length == 0) { Close(); continues = false; continue; }
      if (IsBullet(line))
      {
        if (paragraph is not null) Close();
        items ??= [];
        items.Add(line.Length > 1 ? line[2..] : "");
      }
      else if (items is not null)
      {
        if (continues) items[^1] += "\n" + line;
        else { Close(); paragraph = line; }
      }
      else paragraph = paragraph is null ? line : paragraph + (continues ? "\n" : " ") + line;
      continues = EndsWithBreak(line);
    }
    Close();
    return blocks;
  }

  /// <summary>One line: list items and inline sections. Bullets or blank lines are a validation error at <paramref name="path"/>.</summary>
  public static IReadOnlyList<RichInline> ParseLine(string markdown, string path)
  {
    ArgumentNullException.ThrowIfNull(markdown);
    var lines = Lines(markdown).ToList();
    while (lines.Count > 0 && lines[0].Length == 0) lines.RemoveAt(0);
    while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
    if (lines.Any(line => line.Length == 0)) throw new ToolException(ToolError.Validation(path, "one paragraph only, without blank lines"));
    if (lines.Any(IsBullet)) throw new ToolException(ToolError.Validation(path, "one line only, without bullets"));
    var raw = new StringBuilder();
    for (var i = 0; i < lines.Count; i++)
    {
      if (i > 0) raw.Append(EndsWithBreak(lines[i - 1]) ? '\n' : ' ');
      raw.Append(lines[i]);
    }
    return ParseInlines(raw.ToString());
  }

  private static string[] Lines(string markdown) => markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

  private static bool IsBullet(string line) => line == "-" || line.StartsWith("- ", StringComparison.Ordinal);

  private static bool EndsWithBreak(string line)
  {
    var count = 0;
    for (var i = line.Length - 1; i >= 0 && line[i] == '\\'; i--) count++;
    return count % 2 == 1;
  }

  private enum Kind { Text, Bold, Italic, UnderlineOpen, UnderlineClose, Break, LinkStart, LinkEnd }

  private sealed record Token(Kind Kind, string Value = "")
  {
    public bool Literal { get; set; }
  }

  private static IReadOnlyList<RichInline> ParseInlines(string raw)
  {
    var tokens = new List<Token>();
    Tokenize(raw, tokens, insideLink: false);
    Pair(tokens);
    return Evaluate(tokens);
  }

  private static void Tokenize(string raw, List<Token> tokens, bool insideLink)
  {
    var text = new StringBuilder();
    void Flush() { if (text.Length > 0) { tokens.Add(new Token(Kind.Text, text.ToString())); text.Clear(); } }
    void Add(Kind kind, string value = "") { Flush(); tokens.Add(new Token(kind, value)); }
    var i = 0;
    while (i < raw.Length)
    {
      var c = raw[i];
      if (c == '\\')
      {
        if (i + 1 == raw.Length) { Add(Kind.Break); i++; continue; }
        var next = raw[i + 1];
        if (next == '\n') { Add(Kind.Break); i += 2; continue; }
        if (char.IsAscii(next) && char.IsPunctuation(next) || char.IsAscii(next) && char.IsSymbol(next)) { text.Append(next); i += 2; continue; }
        text.Append(c);
        i++;
        continue;
      }
      if (c == '\n') { text.Append(' '); i++; continue; }
      if (c == '*')
      {
        var run = 0;
        while (i + run < raw.Length && raw[i + run] == '*') run++;
        for (var k = 0; k < run / 2; k++) Add(Kind.Bold, "**");
        if (run % 2 == 1) Add(Kind.Italic, "*");
        i += run;
        continue;
      }
      if (string.CompareOrdinal(raw, i, "<u>", 0, 3) == 0) { Add(Kind.UnderlineOpen, "<u>"); i += 3; continue; }
      if (string.CompareOrdinal(raw, i, "</u>", 0, 4) == 0) { Add(Kind.UnderlineClose, "</u>"); i += 4; continue; }
      if (c == '[' && !insideLink && TryLink(raw, i, out var label, out var url, out var end))
      {
        Add(Kind.LinkStart, url);
        Tokenize(label, tokens, insideLink: true);
        Add(Kind.LinkEnd);
        i = end;
        continue;
      }
      text.Append(c);
      i++;
    }
    Flush();
  }

  /// <summary>`[label](url)` at <paramref name="start"/>, with an unescaped `]`, no line break in the label and a safe URL with balanced parentheses.</summary>
  private static bool TryLink(string raw, int start, out string label, out string url, out int end)
  {
    label = url = "";
    end = start;
    var close = -1;
    for (var i = start + 1; i < raw.Length; i++)
    {
      if (raw[i] == '\\') { i++; continue; }
      if (raw[i] == '\n') return false;
      if (raw[i] == ']') { close = i; break; }
    }
    if (close < 0 || close + 1 >= raw.Length || raw[close + 1] != '(') return false;
    // Review R1: `\`, `(` and `)` may be escaped in the URL, so a valid URL with an unmatched parenthesis round-trips;
    // unescaped parentheses still nest, so a model's `…/X_(y)` reads as written.
    var depth = 0;
    var urlEnd = -1;
    var target = new StringBuilder();
    for (var i = close + 2; i < raw.Length; i++)
    {
      if (raw[i] == '\\' && i + 1 < raw.Length && raw[i + 1] is '\\' or '(' or ')') { target.Append(raw[++i]); continue; }
      if (raw[i] == '(') depth++;
      else if (raw[i] == ')')
      {
        if (depth == 0) { urlEnd = i; break; }
        depth--;
      }
      else if (char.IsWhiteSpace(raw[i])) return false;
      target.Append(raw[i]);
    }
    if (urlEnd < 0) return false;
    url = target.ToString();
    if (!SafeUrl.IsValid(url)) return false;
    label = raw[(start + 1)..close];
    end = urlEnd + 1;
    return true;
  }

  /// <summary>Sequential pairing per delimiter kind; an unpaired delimiter becomes literal text.</summary>
  private static void Pair(List<Token> tokens)
  {
    foreach (var kind in new[] { Kind.Bold, Kind.Italic })
    {
      var all = tokens.Where(t => t.Kind == kind).ToList();
      if (all.Count % 2 == 1) all[^1].Literal = true;
    }
    var open = new Stack<Token>();
    foreach (var token in tokens)
    {
      if (token.Kind == Kind.UnderlineOpen) open.Push(token);
      else if (token.Kind == Kind.UnderlineClose)
      {
        if (open.Count > 0) open.Pop();
        else token.Literal = true;
      }
    }
    foreach (var unclosed in open) unclosed.Literal = true;
  }

  private static List<RichInline> Evaluate(List<Token> tokens)
  {
    var result = new List<RichInline>();
    bool bold = false, italic = false;
    var underline = 0;
    string? linkUrl = null;
    var linkRuns = new List<TextRun>();
    void Text(string value)
    {
      if (value.Length == 0) return;
      var run = new TextRun(value, bold, italic, underline > 0);
      if (linkUrl is not null) linkRuns.Add(run);
      else result.Add(run);
    }
    foreach (var token in tokens)
    {
      if (token.Literal) { Text(token.Value); continue; }
      switch (token.Kind)
      {
        case Kind.Text: Text(token.Value); break;
        case Kind.Bold: bold = !bold; break;
        case Kind.Italic: italic = !italic; break;
        case Kind.UnderlineOpen: underline++; break;
        case Kind.UnderlineClose: underline--; break;
        case Kind.Break: result.Add(new LineBreakInline()); break;
        case Kind.LinkStart: linkUrl = token.Value; linkRuns.Clear(); break;
        case Kind.LinkEnd:
          result.Add(new LinkInline(linkUrl!, [.. linkRuns]));
          linkUrl = null;
          break;
        default: throw new InvalidOperationException(token.Kind.ToString());
      }
    }
    return Normalize(result);
  }

  /// <summary>As the editor's `normalizeInlines`: no empty runs or links, equal neighbours merged.</summary>
  private static List<RichInline> Normalize(IEnumerable<RichInline> inlines)
  {
    var result = new List<RichInline>();
    foreach (var inline in inlines)
    {
      switch (inline)
      {
        case TextRun { Value.Length: 0 }: continue;
        case TextRun run when result.Count > 0 && result[^1] is TextRun last && SameMarks(last, run):
          result[^1] = last with { Value = last.Value + run.Value };
          continue;
        case LinkInline link:
          var children = NormalizeRuns(link.Children);
          if (children.Count == 0) continue;
          if (result.Count > 0 && result[^1] is LinkInline previous && previous.Url == link.Url)
            result[^1] = new LinkInline(link.Url, NormalizeRuns([.. previous.Children, .. children]));
          else result.Add(new LinkInline(link.Url, children));
          continue;
        default:
          result.Add(inline);
          continue;
      }
    }
    return result;
  }

  private static List<TextRun> NormalizeRuns(IEnumerable<TextRun> runs)
  {
    var result = new List<TextRun>();
    foreach (var run in runs)
    {
      if (run.Value.Length == 0) continue;
      if (result.Count > 0 && SameMarks(result[^1], run)) result[^1] = result[^1] with { Value = result[^1].Value + run.Value };
      else result.Add(run);
    }
    return result;
  }

  private static bool SameMarks(TextRun a, TextRun b) => a.Bold == b.Bold && a.Italic == b.Italic && a.Underline == b.Underline;

  // ---------------------------------------------------------------- write

  public static string Write(IReadOnlyList<RichBlock> blocks)
  {
    ArgumentNullException.ThrowIfNull(blocks);
    return string.Join("\n\n", blocks.Select(block => block switch
    {
      ParagraphBlock { Inlines.Count: 0 } => EmptyParagraph,
      ParagraphBlock p => Paragraph(p.Inlines),
      BulletListBlock list => string.Join("\n", list.Items.Select(item => "- " + EscapeLines(WriteInlines(item), skipFirst: true))),
      _ => throw new ArgumentOutOfRangeException(nameof(blocks)),
    }));
  }

  public static string WriteLine(IReadOnlyList<RichInline> inlines)
  {
    ArgumentNullException.ThrowIfNull(inlines);
    return EscapeLines(WriteInlines(inlines), skipFirst: false);
  }

  private static string Paragraph(IReadOnlyList<RichInline> inlines)
  {
    var text = EscapeLines(WriteInlines(inlines), skipFirst: false);
    return text == EmptyParagraph ? "\\" + text : text;
  }

  /// <summary>A line that would read as a bullet starts with an escaped dash instead.</summary>
  private static string EscapeLines(string text, bool skipFirst) =>
    string.Join("\n", text.Split('\n').Select((line, index) => (index > 0 || !skipFirst) && IsBullet(line) ? "\\" + line : line));

  private static string WriteInlines(IReadOnlyList<RichInline> inlines)
  {
    var output = new StringBuilder();
    (bool Bold, bool Italic, bool Underline) state = (false, false, false);
    void Move((bool Bold, bool Italic, bool Underline) to)
    {
      if (state.Underline && !to.Underline) output.Append("</u>");
      if (state.Italic && !to.Italic) output.Append('*');
      if (state.Bold && !to.Bold) output.Append("**");
      if (!state.Bold && to.Bold) output.Append("**");
      if (!state.Italic && to.Italic) output.Append('*');
      if (!state.Underline && to.Underline) output.Append("<u>");
      state = to;
    }
    void Run(TextRun run)
    {
      if (run.Value.Length == 0) return;
      Move((run.Bold, run.Italic, run.Underline));
      Escape(output, run.Value);
    }
    foreach (var inline in inlines)
    {
      switch (inline)
      {
        case TextRun run: Run(run); break;
        case LineBreakInline:
          // Marks close before a break, so each line reads on its own.
          Move((false, false, false));
          output.Append("\\\n");
          break;
        case LinkInline link:
          output.Append('[');
          foreach (var child in link.Children) Run(child);
          output.Append("](");
          foreach (var c in link.Url)
          {
            if (c is '\\' or '(' or ')') output.Append('\\');
            output.Append(c);
          }
          output.Append(')');
          break;
        default: throw new ArgumentOutOfRangeException(nameof(inlines));
      }
    }
    Move((false, false, false));
    // A trailing line break is the backslash alone; the newline after it would start an empty line.
    if (output.Length > 0 && output[^1] == '\n') output.Length--;
    return output.ToString();
  }

  private static void Escape(StringBuilder output, string value)
  {
    foreach (var c in value)
    {
      if (c is '\\' or '*' or '[' or ']' or '<') output.Append('\\');
      output.Append(c);
    }
  }
}
