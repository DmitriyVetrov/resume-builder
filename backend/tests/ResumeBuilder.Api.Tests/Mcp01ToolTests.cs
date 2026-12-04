using System.Text.Json;
using System.Text.Json.Nodes;
using ResumeBuilder.Application.Resumes;
using ResumeBuilder.Domain.Resumes;
using Xunit;
using static ResumeBuilder.Api.Tests.Mcp01;

namespace ResumeBuilder.Api.Tests;

/// <summary>TL-01…TL-08, CC-01…CC-04 and SN-01…SN-03 (MCP-01 test-plan.md): the tools over the real host.</summary>
[Collection("P07")]
public sealed class Mcp01ToolTests(P07Containers containers)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static async Task<(P07Host Host, McpUser User, Tokens Tokens)> Connected(P07Containers containers)
  {
    var host = Host(containers);
    var user = await SignIn(host);
    return (host, user, await Connect(host, user));
  }

  private static string Section(JsonNode outline, string title) =>
    outline["sections"]!.AsArray().Single(s => s!["title"]!.ToString() == title)!["sectionId"]!.ToString();

  // ---------------------------------------------------------------- TL

  [Fact]
  public async Task TL01CreateResumeStoresAValidDocument()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _ = host;
    var result = await Tool(host, tokens.Access, "create_resume", Args("""
      { "title": "From a CV", "templateId": "T4", "accentPreset": 1, "language": "en",
        "header": { "fullName": "Alex Sample", "headline": "Platform Engineer", "contacts": [{ "kind": "email", "text": "alex@example.com" }] },
        "sections": [{ "type": "text", "title": "Summary", "text": "Builds **reliable** systems." },
                     { "type": "entries", "title": "Experience", "entries": [{ "title": "Engineer", "organization": "Acme", "start": { "year": 2020, "month": 3 }, "end": "present", "description": "- Shipped\n- Led" }] }] }
      """));
    Assert.False(result.IsError, result.Body.ToJsonString());
    var id = Guid.Parse(result.Body["resumeId"]!.ToString());
    Assert.Equal($"{Base}/resumes/{id}/edit", result.Body["editorUrl"]!.ToString());
    Assert.Equal(1, result.Version);
    Assert.Equal(4, result.Body["createdIds"]!.AsArray().Count);
    var stored = await user.Api.Get($"/api/v1/resumes/{id}");
    Assert.Equal(200, stored.Code);
    Assert.True(P07Contract.IsValid("ResumeDocument", stored.Json["document"]!.ToJsonString()));
    Assert.Equal(("T4", 1, 4), (stored.Json["document"]!["templateId"]!.ToString(), stored.Json["document"]!["accentPreset"]!.GetValue<int>(), stored.Json["document"]!["layout"]!["sectionSpacing"]!.GetValue<int>()));
    var library = await user.Api.Get("/api/v1/resumes");
    Assert.Contains(library.Json["items"]!.AsArray(), item => item!["id"]!.ToString() == id.ToString());
  }

  [Fact]
  public async Task TL02OutlineAndSection()
  {
    var (host, _, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var outline = await Outline(host, tokens.Access, id);
    Assert.Equal(version, outline["version"]!.GetValue<long>());
    Assert.Equal(["Summary", "Experience", "Skills"], outline["sections"]!.AsArray().Select(s => s!["title"]!.ToString()));
    var section = await Tool(host, tokens.Access, "get_section", new JsonObject { ["resumeId"] = id.ToString(), ["sectionId"] = Section(outline, "Experience") });
    Assert.False(section.IsError);
    Assert.Equal("Acme", section.Body["entries"]![0]!["organization"]!.ToString());
  }

  [Fact]
  public async Task TL03ASequenceOfElementEdits()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var outline = await Outline(host, tokens.Access, id);
    var headline = await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["headline"] = "Staff Engineer" });
    Assert.Equal(version + 1, headline.Version);
    var summary = await Tool(host, tokens.Access, "update_section", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = headline.Version, ["sectionId"] = Section(outline, "Summary"), ["text"] = "Shorter." });
    var entry = await Tool(host, tokens.Access, "add_entry", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = summary.Version, ["sectionId"] = Section(outline, "Experience"), ["entry"] = new JsonObject { ["title"] = "Intern", ["start"] = new JsonObject { ["year"] = 2018, ["month"] = null } } });
    Assert.Equal(version + 3, entry.Version);
    var document = (await user.Api.Get($"/api/v1/resumes/{id}")).Json["document"]!;
    Assert.Equal("Staff Engineer", document["header"]!["headline"]!.ToString());
    Assert.Equal("Shorter.", document["sections"]![0]!["content"]!["body"]![0]!["inlines"]![0]!["value"]!.ToString());
    Assert.Equal(2, document["sections"]![1]!["content"]!["entries"]!.AsArray().Count);
  }

  [Fact]
  public async Task TL04ListResumesPagesAndSkipsTheTrash()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var ids = new List<Guid>();
    for (var i = 0; i < 3; i++) { ids.Add((await CreateResume(host, tokens.Access, $"R{i}")).Id); host.Time.Advance(TimeSpan.FromSeconds(1)); }
    var trashed = await user.Api.Trash(ids[0], $"\"{await user.Api.CurrentVersion(ids[0])}\"");
    Assert.Equal(200, trashed.Code);
    var listed = await Tool(host, tokens.Access, "list_resumes", new JsonObject());
    Assert.Equal([ids[2], ids[1]], listed.Body["items"]!.AsArray().Select(i => Guid.Parse(i!["resumeId"]!.ToString())));
  }

  private static IEnumerable<(string Tool, JsonObject Args)> ResumeScopedCalls(Guid id, long version, JsonNode outline)
  {
    var r = id.ToString();
    var text = Section(outline, "Summary");
    var entries = Section(outline, "Experience");
    var entry = outline["sections"]!.AsArray().Single(s => s!["title"]!.ToString() == "Experience")!["summary"]!["entries"]![0]!["entryId"]!.ToString();
    JsonObject W(JsonObject o) { o["resumeId"] = r; o["expectedVersion"] = version; return o; }
    yield return ("get_resume_outline", new JsonObject { ["resumeId"] = r });
    yield return ("get_section", new JsonObject { ["resumeId"] = r, ["sectionId"] = text });
    yield return ("update_header", W(new JsonObject { ["headline"] = "x" }));
    yield return ("set_contacts", W(new JsonObject { ["contacts"] = new JsonArray() }));
    yield return ("add_section", W(new JsonObject { ["type"] = "text", ["title"] = "x", ["text"] = "x" }));
    yield return ("update_section", W(new JsonObject { ["sectionId"] = text, ["title"] = "x" }));
    yield return ("remove_section", W(new JsonObject { ["sectionId"] = text }));
    yield return ("move_section", W(new JsonObject { ["sectionId"] = text, ["position"] = 1 }));
    yield return ("add_entry", W(new JsonObject { ["sectionId"] = entries, ["entry"] = new JsonObject { ["title"] = "x" } }));
    yield return ("update_entry", W(new JsonObject { ["sectionId"] = entries, ["entryId"] = entry, ["title"] = "x" }));
    yield return ("remove_entry", W(new JsonObject { ["sectionId"] = entries, ["entryId"] = entry }));
    yield return ("move_entry", W(new JsonObject { ["sectionId"] = entries, ["entryId"] = entry, ["position"] = 0 }));
    yield return ("replace_entries", W(new JsonObject { ["sectionId"] = entries, ["entries"] = new JsonArray() }));
  }

  [Fact]
  public async Task TL05AnotherUsersResumeIsNotFoundForEveryTool()
  {
    var (host, alice, aliceTokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, aliceTokens.Access);
    var outline = await Outline(host, aliceTokens.Access, id);
    var before = (await alice.Api.Get($"/api/v1/resumes/{id}")).Body;
    var bob = await Connect(host, await SignIn(host));
    var calls = ResumeScopedCalls(id, version, outline).ToArray();
    Assert.Equal(13, calls.Length);
    foreach (var (tool, args) in calls)
      Assert.True((await Tool(host, bob.Access, tool, args)).ErrorCode == "not_found", tool);
    Assert.Equal(before, (await alice.Api.Get($"/api/v1/resumes/{id}")).Body);
  }

  [Fact]
  public async Task TL06ATrashedResumeIsTrashedForEveryWriteTool()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var outline = await Outline(host, tokens.Access, id);
    Assert.Equal(200, (await user.Api.Trash(id, $"\"{version}\"")).Code);
    foreach (var (tool, args) in ResumeScopedCalls(id, version, outline).Where(c => !c.Tool.StartsWith("get_", StringComparison.Ordinal)))
      Assert.True((await Tool(host, tokens.Access, tool, args)).ErrorCode == "trashed", tool);
  }

  [Fact]
  public async Task TL07CreateAtTheResumeLimitIsLimitReached()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var blank = ResumeDocumentReader.Read(JsonDocument.Parse(P07Docs.Blank().ToJsonString()).RootElement).Document!;
    for (var i = 0; i < ResumeLimits.ResumesPerUser; i++)
      Assert.Equal(ResumeInsertOutcome.Created, await containers.Store.InsertWithinLimitAsync(ResumeAggregate.Create(Guid.CreateVersion7(), user.Id, blank, null, host.Time.UtcNow), ResumeLimits.ResumesPerUser, Ct));
    var result = await Tool(host, tokens.Access, "create_resume", Args("""{ "title": "x", "templateId": "T1", "language": "en", "header": { "fullName": "x" }, "sections": [] }"""));
    Assert.Equal("limit_reached", result.ErrorCode);
  }

  [Fact]
  public async Task TL08ErrorsAreToolErrorsThatEchoNoContent()
  {
    var (host, _, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var marker = "MARKER-" + new string('x', 200);
    var result = await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["headline"] = marker });
    Assert.True(result.IsError);
    Assert.Equal("validation", result.ErrorCode);
    Assert.Equal("header.headline", result.Body["error"]!["path"]!.ToString());
    Assert.Contains("at most 200 characters, got 207", result.Body["error"]!["message"]!.ToString(), StringComparison.Ordinal);
    Assert.DoesNotContain("MARKER", result.Body.ToJsonString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task TL09AnArgumentOfTheWrongTypeLeavesTheResumeUnchanged()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var before = (await user.Api.Get($"/api/v1/resumes/{id}")).Body;
    var result = await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["fullName"] = 42 });
    Assert.Equal("validation", result.ErrorCode);
    Assert.Equal("fullName", result.Body["error"]!["path"]!.ToString());
    Assert.Equal(before, (await user.Api.Get($"/api/v1/resumes/{id}")).Body);
    // Review D1: an explicit null on a non-nullable field is no "omitted" and no default either.
    var erase = await Tool(host, tokens.Access, "set_contacts", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["contacts"] = null });
    Assert.Equal(("validation", "contacts"), (erase.ErrorCode, erase.Body["error"]!["path"]!.ToString()));
    Assert.Equal(before, (await user.Api.Get($"/api/v1/resumes/{id}")).Body);
  }

  // ---------------------------------------------------------------- CC (ADR-029, DD-MCP-06)

  private static async Task<(JsonNode Document, long Version)> Stored(McpUser user, Guid id)
  {
    var response = await user.Api.Get($"/api/v1/resumes/{id}");
    return (response.Json["document"]!, response.Version);
  }

  private static async Task<long> EditorRenames(McpUser user, Guid id, int sectionIndex, string title)
  {
    var (document, version) = await Stored(user, id);
    document["sections"]![sectionIndex]!["title"] = title;
    var put = await user.Api.Put(id, document, $"\"{version}\"");
    Assert.Equal(200, put.Code);
    return put.Json["version"]!.GetValue<long>();
  }

  [Fact]
  public async Task CC01AnAgentEditOfAnotherSectionRebasesOverAnEditorWrite()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var outline = await Outline(host, tokens.Access, id);
    await EditorRenames(user, id, 0, "Profile");
    var result = await Tool(host, tokens.Access, "update_section", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["sectionId"] = Section(outline, "Skills"), ["title"] = "Tools" });
    Assert.False(result.IsError, result.Body.ToJsonString());
    var (document, _) = await Stored(user, id);
    Assert.Equal(("Profile", "Tools"), (document["sections"]![0]!["title"]!.ToString(), document["sections"]![2]!["title"]!.ToString()));
  }

  [Fact]
  public async Task CC02AnAgentEditOfTheSameSectionConflicts()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var outline = await Outline(host, tokens.Access, id);
    await EditorRenames(user, id, 0, "Profile");
    var result = await Tool(host, tokens.Access, "update_section", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["sectionId"] = Section(outline, "Summary"), ["title"] = "About" });
    Assert.Equal("conflict", result.ErrorCode);
    Assert.Equal("Profile", (await Stored(user, id)).Document["sections"]![0]!["title"]!.ToString());
  }

  [Fact]
  public async Task CC03ARetriedAddEntryDoesNotDuplicate()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var call = new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["sectionId"] = Section(await Outline(host, tokens.Access, id), "Experience"), ["entry"] = new JsonObject { ["title"] = "Lead" } };
    Assert.False((await Tool(host, tokens.Access, "add_entry", call.DeepClone())).IsError);
    Assert.Equal("conflict", (await Tool(host, tokens.Access, "add_entry", call.DeepClone())).ErrorCode);
    Assert.Equal(2, (await Stored(user, id)).Document["sections"]![1]!["content"]!["entries"]!.AsArray().Count);
  }

  [Fact]
  public async Task CC04AnEditorWithAStaleVersionGets412AndNothingIsLost()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var (editorView, _) = await Stored(user, id);
    var agent = await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["headline"] = "From the agent" });
    Assert.False(agent.IsError);
    editorView["header"]!["fullName"] = "From the editor";
    var stale = await user.Api.Put(id, editorView, $"\"{version}\"");
    Assert.Equal(412, stale.Code);
    Assert.Equal(agent.Version, stale.Json["currentVersion"]!.GetValue<long>());
    var copy = await user.Api.Create(editorView);
    Assert.Equal(201, copy.Code);
    Assert.Equal("From the agent", (await Stored(user, id)).Document["header"]!["headline"]!.ToString());
    Assert.Equal("From the editor", copy.Json["document"]!["header"]!["fullName"]!.ToString());
  }

  // ---------------------------------------------------------------- SN (ADR-056 §6, DD-MCP-10, DD-MCP-33)

  private static async Task<JsonArray> Snapshots(McpUser user, Guid id) => (await user.Api.Get($"/api/v1/resumes/{id}/snapshots")).Json["items"]!.AsArray();

  [Fact]
  public async Task SN01TheFirstAgentWriteSnapshotsThePreviousVersion()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["headline"] = "x" });
    var snapshot = Assert.Single(await Snapshots(user, id), s => s!["reason"]!.ToString() == "before_agent_edit")!;
    Assert.Equal(version, snapshot["resumeVersion"]!.GetValue<long>());
  }

  [Fact]
  public async Task SN02OnePerThirtyMinutes()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var v = (await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["headline"] = "a" })).Version;
    host.Time.Advance(TimeSpan.FromMinutes(20));
    v = (await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = v, ["headline"] = "b" })).Version;
    Assert.Single(await Snapshots(user, id), s => s!["reason"]!.ToString() == "before_agent_edit");
    host.Time.Advance(TimeSpan.FromMinutes(31));
    await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = v, ["headline"] = "c" });
    var agentSnapshots = (await Snapshots(user, id)).Where(s => s!["reason"]!.ToString() == "before_agent_edit").ToArray();
    Assert.Equal(2, agentSnapshots.Length);
    Assert.Contains(agentSnapshots, s => s!["resumeVersion"]!.GetValue<long>() == v);
  }

  [Fact]
  public async Task SN03TheBrowserStillMakesBeforeExportAndAnExistingSnapshotIsRelabelled()
  {
    var (host, user, tokens) = await Connected(containers);
    using var _h = host;
    var (id, version) = await CreateResume(host, tokens.Access);
    var exported = await user.Api.Snapshot(id);
    Assert.Equal("before_export", exported.Json["reason"]!.ToString());
    await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["headline"] = "x" });
    // P07's automatic snapshot of the new version may exist too; the version before the write has exactly one, relabelled.
    var snapshot = Assert.Single(await Snapshots(user, id), s => s!["resumeVersion"]!.GetValue<long>() == version)!;
    Assert.Equal("before_agent_edit", snapshot["reason"]!.ToString());
    Assert.True(P07Contract.IsValid("SnapshotPage", (await user.Api.Get($"/api/v1/resumes/{id}/snapshots")).Body));
  }
}
