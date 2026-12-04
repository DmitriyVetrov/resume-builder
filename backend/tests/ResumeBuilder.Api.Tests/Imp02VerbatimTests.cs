using ResumeBuilder.Application.CvImport;
using Xunit;

namespace ResumeBuilder.Api.Tests;

/// <summary>
/// IMP-02 E-01…E-07 (AC-IMP2-01, DD-IMP2-02): the extraction escapes `&amp; &lt; &gt; &quot;` so its three-tag markup
/// stays unambiguous; the verbatim check decodes exactly those four entities, once, after removing the tags, on both
/// sides. No new leniency: a literal tag in the source never becomes markup, and every V-01…V-10 rule still holds.
/// </summary>
public sealed class Imp02VerbatimTests
{
  private static VerbatimSource Source(string text) => new(text);

  [Fact]
  public void E01AnAmpersandMatchesItsEntityInTheSource() =>
    Assert.True(Source("[M b] Acme &amp; Sons").HasText("Acme & Sons"));

  [Fact]
  public void E02ADraftThatEchoesTheEntityMatchesToo() =>
    Assert.True(Source("[M b] Acme &amp; Sons").HasText("Acme &amp; Sons"));

  [Fact]
  public void E03QuotesAndAngleBracketsMatchTheirEntities()
  {
    var source = Source("[M] Said &quot;quoted&quot; about &lt;tag&gt; once");
    Assert.True(source.HasText("Said \"quoted\""));
    Assert.True(source.HasText("about <tag> once"));
  }

  /// <summary>
  /// Single pass. The source `&amp;lt;` is a CV that literally shows `&lt;`. A draft holding the same encoded
  /// literal matches; a draft whose markup means `<` does not, whether written as `<` or as `&lt;` (refined from the
  /// test plan's wording, DD-IMP2-08: both sides are decoded, as AC-IMP2-01 requires).
  /// </summary>
  [Fact]
  public void E04DecodingIsSinglePass()
  {
    var source = Source("[M] Escape with &amp;lt; here");
    Assert.True(source.HasText("Escape with &amp;lt; here"));
    Assert.False(source.HasText("Escape with < here"));
    Assert.False(source.HasText("Escape with &lt; here"));
  }

  [Fact]
  public void E05AnEscapedTagInTheSourceNeverBecomesMarkup()
  {
    var source = Source("[M] &lt;b&gt;bold&lt;/b&gt; text");
    Assert.True(source.HasText("&lt;b&gt;bold&lt;/b&gt; text"));
    Assert.False(source.HasText("bold text"));
    Assert.False(source.HasText("<b>bold</b> text"));
  }

  [Fact]
  public void E06AnHrefWithAnEntityMatchesItsDecodedUrl()
  {
    var source = Source("[M] <a href=\"https://x.example/?a=1&amp;b=2\">report</a>");
    Assert.True(source.HasHref("https://x.example/?a=1&b=2"));
    Assert.False(source.HasHref("https://x.example/?a=1&b=3"));
  }

  [Fact]
  public void E07EverythingElseStaysAsStrict()
  {
    var source = Source("[M b] Acme &amp; Sons\n[M] Shelbyville\n[M] Jan 2020 - Feb 2023");
    Assert.False(source.HasText("Acme & Sonz"));
    Assert.False(source.HasText("Acme and Sons"));
    Assert.False(source.HasText("Acme & Sons Jan 2020 - Feb 2023"));
    Assert.True(source.HasText("Acme & Sons Shelbyville"));
  }
}
