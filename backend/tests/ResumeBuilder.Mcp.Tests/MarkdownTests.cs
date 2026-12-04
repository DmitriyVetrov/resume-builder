using System.Text.Json.Nodes;
using ResumeBuilder.Domain.Resumes;
using Xunit;
using static ResumeBuilder.Mcp.Tests.Ast;

namespace ResumeBuilder.Mcp.Tests;

/// <summary>MD-01…MD-16 (test-plan.md): the Markdown subset of DD-MCP-05 and DD-MCP-34.</summary>
public sealed class MarkdownTests
{
  private static void Parses(string markdown, params RichBlock[] expected) => Assert.Equal(Ast.Json(expected), Ast.Json(McpMarkdown.ParseBlocks(markdown)));
  private static void Writes(IReadOnlyList<RichBlock> blocks, string expected) => Assert.Equal(expected, McpMarkdown.Write(blocks));

  [Fact]
  public void MD01ParagraphsAreSeparatedByABlankLine()
  {
    Parses("Plain text", P(T("Plain text")));
    Parses("first\n\nsecond", P(T("first")), P(T("second")));
    Parses("\n\nfirst\n\n\n\nsecond\n\n", P(T("first")), P(T("second")));
    Parses("one\ntwo", P(T("one two")));
    Writes(Blocks(P(T("first")), P(T("second"))), "first\n\nsecond");
  }

  [Fact]
  public void MD02MarksAndTheirCombinations()
  {
    Parses("**b** *i* <u>u</u>", P(T("b", b: true), T(" "), T("i", i: true), T(" "), T("u", u: true)));
    Parses("***bi***", P(T("bi", b: true, i: true)));
    Parses("**<u>*biu*</u>**", P(T("biu", b: true, i: true, u: true)));
    Parses("**a*b***c", P(T("a", b: true), T("b", b: true, i: true), T("c")));
    Writes(Blocks(P(T("a", b: true), T("b", b: true, i: true), T("c"))), "**a*b***c");
    Writes(Blocks(P(T("x", u: true))), "<u>x</u>");
  }

  [Fact]
  public void MD03Links()
  {
    Parses("see [the site](https://example.com)", P(T("see "), L("https://example.com", T("the site"))));
    Parses("[**bold** link](https://example.com/a)", P(L("https://example.com/a", T("bold", b: true), T(" link"))));
    Parses("[mail](mailto:a@example.com) [call](tel:+34600123456)", P(L("mailto:a@example.com", T("mail")), T(" "), L("tel:+34600123456", T("call"))));
    Parses("[w](https://en.wikipedia.org/wiki/X_(y))", P(L("https://en.wikipedia.org/wiki/X_(y)", T("w"))));
    Writes(Blocks(P(L("https://a.invalid", T("a")), L("https://b.invalid", T("b")))), "[a](https://a.invalid)[b](https://b.invalid)");
  }

  [Theory]
  [InlineData("[x](javascript:alert(1))")]
  [InlineData("[x](https://exa mple.com)")]
  [InlineData("[x](ftp://example.com)")]
  [InlineData("[x]()")]
  public void MD04AnUnsafeLinkStaysLiteral(string markdown) => Parses(markdown, P(T(markdown)));

  [Fact]
  public void MD04AUrlOver2048CharactersStaysLiteral()
  {
    var markdown = $"[x](https://example.com/{new string('a', 2048)})";
    Parses(markdown, P(T(markdown)));
  }

  [Fact]
  public void MD05Bullets()
  {
    Parses("- a\n- b", UL([T("a")], [T("b")]));
    Parses("intro\n\n- a\n- b\n\nafter", P(T("intro")), UL([T("a")], [T("b")]), P(T("after")));
    Parses("intro\n- a", P(T("intro")), UL([T("a")]));
    Parses("- a\n-\n- b", UL([T("a")], [], [T("b")]));
    Parses("- a\n- \n- b", UL([T("a")], [], [T("b")]));
    Writes(Blocks(P(T("intro")), UL([T("a")], [], [T("b")]), P(T("after"))), "intro\n\n- a\n- \n- b\n\nafter");
  }

  [Fact]
  public void MD06ATrailingBackslashIsALineBreak()
  {
    Parses("first\\\nsecond", P(T("first"), BR, T("second")));
    Parses("\\\nmiddle\\", P(BR, T("middle"), BR));
    Parses("- one\\\ntwo\n- three", UL([T("one"), BR, T("two")], [T("three")]));
    Writes(Blocks(P(BR, T("middle"), BR)), "\\\nmiddle\\");
  }

  [Theory]
  [InlineData("# Heading")]
  [InlineData("> quote")]
  [InlineData("`code`")]
  [InlineData("1. first")]
  [InlineData("__not bold__")]
  [InlineData("**unclosed")]
  [InlineData("5 * 3")]
  [InlineData("<u>unclosed")]
  [InlineData("[text without url]")]
  public void MD07UnknownConstructsStayLiteral(string markdown) => Parses(markdown, P(T(markdown)));

  [Fact]
  public void MD07ANestedBulletIsTheTextOfItsLine()
  {
    Parses("- a\n  - b", UL([T("a")]), P(T("  - b")));
  }

  [Theory]
  [InlineData("<b>x</b>")]
  [InlineData("<script>alert(1)</script>")]
  [InlineData("<u onclick=\"x\">y</u>")]
  [InlineData("<i>x</i> & <br>")]
  public void MD08RawHtmlStaysText(string markdown) => Parses(markdown, P(T(markdown)));

  [Fact]
  public void MD09Escapes()
  {
    Parses("\\*not italic\\* \\[x\\] \\<u> \\\\ \\- a", P(T("*not italic* [x] <u> \\ - a")));
    Parses("\\- not a bullet", P(T("- not a bullet")));
    Writes(Blocks(P(T("**not bold** [x](y) <u> a\\b"))), "\\*\\*not bold\\*\\* \\[x\\](y) \\<u> a\\\\b");
    Writes(Blocks(P(T("- dash first"))), "\\- dash first");
    Writes(Blocks(P(T("-"))), "\\-");
    Writes(Blocks(P(T("ends with \\"))), "ends with \\\\");
  }

  [Fact]
  public void MD09AnEmptyParagraphIsNbspAndALiteralNbspIsEscaped()
  {
    Parses("a\n\n&nbsp;\n\nb", P(T("a")), P(), P(T("b")));
    Writes(Blocks(P(T("a")), P(), P(T("b"))), "a\n\n&nbsp;\n\nb");
    Writes(Blocks(P(T("&nbsp;"))), "\\&nbsp;");
    Parses("\\&nbsp;", P(T("&nbsp;")));
    Parses("R&D", P(T("R&D")));
  }

  public static TheoryData<string> CorpusNames() => [.. Corpus().Select(c => c!["name"]!.ToString())];

  private static JsonArray Corpus() => JsonNode.Parse(File.ReadAllText(RepoFile("tests", "fixtures", "rich-text", "corpus.json")))!.AsArray();

  [Theory]
  [MemberData(nameof(CorpusNames))]
  public void MD10TheP09CorpusRoundTrips(string name)
  {
    var blocks = FromJson(Corpus().Single(c => c!["name"]!.ToString() == name)!["blocks"]!.AsArray());
    var markdown = McpMarkdown.Write(blocks);
    Assert.Equal(Ast.Json(blocks), Ast.Json(McpMarkdown.ParseBlocks(markdown)));
  }

  [Fact]
  public void MD10GeneratedCombinationsRoundTrip()
  {
    var runs = new List<RichInline>();
    for (var mask = 0; mask < 8; mask++) runs.Add(T($"r{mask} *[<\\", (mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0));
    var paragraph = new List<RichInline>(runs) { BR, L("https://example.com/(x)", T("l", b: true), T("m", i: true, u: true)), T("tail") };
    var blocks = Blocks(P([.. paragraph]), UL([.. runs], [BR], [L("tel:+1", T("t"))]), P());
    Assert.Equal(Ast.Json(blocks), Ast.Json(McpMarkdown.ParseBlocks(McpMarkdown.Write(blocks))));
  }

  [Theory]
  [InlineData("Plain text")]
  [InlineData("first\n\nsecond")]
  [InlineData("**a*b***c")]
  [InlineData("see [the site](https://example.com)")]
  [InlineData("intro\n\n- a\n- \n- b\n\nafter")]
  [InlineData("\\\nmiddle\\")]
  [InlineData("a\n\n&nbsp;\n\nb")]
  public void MD11CanonicalMarkdownRoundTrips(string markdown) => Assert.Equal(markdown, McpMarkdown.Write(McpMarkdown.ParseBlocks(markdown)));

  /// <summary>MD-17 (review R1): a contract-valid URL with an unmatched parenthesis or a backslash keeps its exact value.</summary>
  [Theory]
  [InlineData("https://example.com/a)")]
  [InlineData("https://example.com/(a")]
  [InlineData("https://example.com/a\\b(c))d")]
  public void MD17AValidUrlWithUnbalancedParenthesesOrABackslashRoundTrips(string url)
  {
    var blocks = Blocks(P(L(url, T("x")), T(" after")));
    Assert.Equal(Ast.Json(blocks), Ast.Json(McpMarkdown.ParseBlocks(McpMarkdown.Write(blocks))));
  }

  [Fact]
  public void MD12EqualNeighboursMergeAndEmptyRunsDrop()
  {
    Parses("**a****b**", P(T("ab", b: true)));
    Parses("[a](https://x.invalid)[b](https://x.invalid)", P(L("https://x.invalid", T("ab"))));
    Writes(Blocks(P(T("a"), T(""), T("b"))), "ab");
  }

  [Fact]
  public void MD13TheOneLineForm()
  {
    Assert.Equal(Ast.Json([T("a", b: true), BR, T("b")]), Ast.Json(McpMarkdown.ParseLine("**a**\\\nb", "items[0]")));
    Assert.Equal("**a**\\\nb", McpMarkdown.WriteLine([T("a", b: true), BR, T("b")]));
    var bullet = Assert.Throws<ToolException>(() => McpMarkdown.ParseLine("- a\n- b", "items[2]"));
    Assert.Equal("validation", bullet.Error.Code);
    Assert.Equal("items[2]", bullet.Error.Path);
    var blank = Assert.Throws<ToolException>(() => McpMarkdown.ParseLine("a\n\nb", "text"));
    Assert.Equal("text", blank.Error.Path);
    Assert.Equal(Ast.Json([T("- a")]), Ast.Json(McpMarkdown.ParseLine("\\- a", "items[0]")));
  }

  [Fact]
  public void MD14EmptyInput()
  {
    Assert.Empty(McpMarkdown.ParseBlocks(""));
    Assert.Empty(McpMarkdown.ParseLine("", "items[0]"));
    Assert.Equal("", McpMarkdown.Write([]));
  }

  [Fact]
  public void MD15CrlfAndCrAreNewlines()
  {
    Parses("first\r\n\r\nsecond\\\rthird", P(T("first")), P(T("second"), BR, T("third")));
  }

  [Fact]
  public void MD16Determinism()
  {
    const string markdown = "**a** [b](https://example.com)\n\n- c\\\nd";
    var first = McpMarkdown.ParseBlocks(markdown);
    Assert.NotEmpty(first);
    Assert.Equal(Ast.Json(first), Ast.Json(McpMarkdown.ParseBlocks(markdown)));
    Assert.Equal(McpMarkdown.Write(first), McpMarkdown.Write(McpMarkdown.ParseBlocks(markdown)));
  }
}
