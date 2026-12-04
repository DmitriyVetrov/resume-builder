using System.Security.Cryptography;
using System.Text;
using ResumeBuilder.Application.Resumes;
using ResumeBuilder.Domain.Resumes;

namespace ResumeBuilder.Mcp;

/// <summary>
/// DD-MCP-29: a SHA-256 per element a tool can target, so a stale call can be rebased without keeping old content.
/// Each value hashes the element's contract JSON, written by the contract's own writer.
/// </summary>
public static class Fingerprints
{
  private static readonly ResumeDocument Frame = new("", "T1", 0, "en", "MonthYearLong",
    new LayoutSettings("M", 10, 10, 1, "A4", new PageMargins(23, 23, 23, 23), null), new ResumeHeader("", "", false, []), []);

  public static IReadOnlyDictionary<string, string> Of(ResumeDocument document)
  {
    ArgumentNullException.ThrowIfNull(document);
    var result = new Dictionary<string, string>(StringComparer.Ordinal)
    {
      ["header.fullName"] = Hash(document.Header.FullName),
      ["header.headline"] = Hash(document.Header.Headline),
      ["header.showPhoto"] = Hash(document.Header.ShowPhoto ? "true" : "false"),
      ["header.contacts"] = Hash(ResumeDocumentWriter.ToJson(Frame with { Header = Frame.Header with { Contacts = document.Header.Contacts } })),
      ["sections.order"] = Hash(string.Join(",", document.Sections.Select(s => s.Id.ToLowerInvariant()))),
    };
    foreach (var section in document.Sections)
    {
      result[$"section:{section.Id.ToLowerInvariant()}"] = Hash(ResumeDocumentWriter.ToJson(Frame with { Sections = [section] }));
      if (section is EntriesSection entries)
        foreach (var entry in entries.Entries)
          result[$"entry:{entry.Id.ToLowerInvariant()}"] = Hash(ResumeDocumentWriter.ToJson(Frame with { Sections = [entries with { Id = "00000000-0000-0000-0000-000000000000", Title = "", Labels = null, Entries = [entry] }] }));
    }
    return result;
  }

  /// <summary>True when the base record exists and every targeted key has the same fingerprint there and in <paramref name="latest"/>.</summary>
  public static bool CanRebase(IReadOnlyDictionary<string, string>? baseline, ResumeDocument latest, IReadOnlyList<string> targets)
  {
    ArgumentNullException.ThrowIfNull(targets);
    if (baseline is null || targets.Count == 0) return false;
    var now = Of(latest);
    return targets.All(key => baseline.TryGetValue(Key(key), out var before) && now.TryGetValue(Key(key), out var after) && before == after);
  }

  private static string Key(string target)
  {
    var colon = target.IndexOf(':', StringComparison.Ordinal);
    return colon < 0 ? target : target[..(colon + 1)] + target[(colon + 1)..].ToLowerInvariant();
  }

  private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
