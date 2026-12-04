using System.Text.Json.Nodes;
using ResumeBuilder.Application.CvImport;
using Xunit;

namespace ResumeBuilder.Api.Tests;

/// <summary>
/// IMP-02 K-03…K-05 (AC-IMP2-04, DD-IMP2-05): the server's verbatim check against the browser's extraction of the
/// synthetic table CV. The two sides share no code; they meet only in the fixtures: the frontend test writes and pins
/// `table-cv.source.txt`, and `table-cv.expected.json` holds the strings a correct draft carries. Messages name a
/// string by its index, never by its text.
/// </summary>
public sealed class Imp02BridgeTests
{
  private static string Fixtures()
  {
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "tests", "fixtures", "imports"))) directory = directory.Parent;
    Assert.NotNull(directory);
    return Path.Combine(directory.FullName, "tests", "fixtures", "imports");
  }

  private static (VerbatimSource Source, JsonObject Expected) Load()
  {
    var golden = Path.Combine(Fixtures(), "table-cv.source.txt");
    Assert.True(File.Exists(golden), "table-cv.source.txt is missing: run the frontend test layout-table.test.ts (K-01), which writes it.");
    var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(Fixtures(), "table-cv.expected.json")))!.AsObject();
    return (new VerbatimSource(File.ReadAllText(golden)), expected);
  }

  private static string[] Strings(JsonObject expected, string name) => expected[name]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();

  [Fact]
  public void K03EveryExpectedStringIsVerbatimInTheExtractedSource()
  {
    var (source, expected) = Load();
    var strings = Strings(expected, "strings");
    Assert.NotEmpty(strings);
    var missing = strings.Select((value, index) => (value, index)).Where(item => !source.HasText(item.value)).Select(item => item.index).ToArray();
    Assert.True(missing.Length == 0, $"strings not verbatim, by index: {string.Join(", ", missing)}");
    var titles = Strings(expected, "titles");
    var missingTitles = titles.Select((value, index) => (value, index)).Where(item => !source.HasText(item.value, ignoreCase: true)).Select(item => item.index).ToArray();
    Assert.True(missingTitles.Length == 0, $"titles not verbatim, by index: {string.Join(", ", missingTitles)}");
  }

  [Fact]
  public void K04NearMissesAreNotVerbatim()
  {
    var (source, expected) = Load();
    var nearMisses = Strings(expected, "nearMisses");
    Assert.Equal(5, nearMisses.Length);
    var matched = nearMisses.Select((value, index) => (value, index)).Where(item => source.HasText(item.value)).Select(item => item.index).ToArray();
    Assert.True(matched.Length == 0, $"near-misses that matched, by index: {string.Join(", ", matched)}");
  }

  [Fact]
  public void K05TheGoldenIsTheFrontendsAndIsNeverSkipped()
  {
    var golden = Path.Combine(Fixtures(), "table-cv.source.txt");
    Assert.True(File.Exists(golden), "table-cv.source.txt is missing: run the frontend test layout-table.test.ts (K-01), which writes it.");
    // The browser's intermediate text: line tags, one block per line, no trailing newline (serialize.ts).
    var lines = File.ReadAllText(golden).Split('\n');
    Assert.All(lines, line => Assert.Matches(@"^\[(M|S)( [a-z0-9.]+)*\] ", line));
  }
}
