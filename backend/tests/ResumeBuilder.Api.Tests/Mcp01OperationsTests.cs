using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ResumeBuilder.Mcp;
using Xunit;
using static ResumeBuilder.Api.Tests.Mcp01;

namespace ResumeBuilder.Api.Tests;

/// <summary>RL-01, RL-02 and LG-01 (MCP-01 test-plan.md): rate limits and content-free logs (DD-MCP-14, DD-MCP-24).</summary>
[Collection("P07")]
public sealed class Mcp01OperationsTests(P07Containers containers)
{
  private static readonly string[] ToolLogFields = ["EventName", "Tool", "Status", "ElapsedMs", "Version", "UserId", "{OriginalFormat}"];

  private static P07Host Limited(P07Containers containers) =>
    Host(containers, services => { services.RemoveAll<McpLimits>(); services.AddSingleton(new McpLimits(ReadPerHour: 3, WritePerHour: 2)); });

  [Fact]
  public async Task RL01WritesOverTheLimitAreRateLimited()
  {
    using var host = Limited(containers);
    var tokens = await Connect(host, await SignIn(host));
    var (id, version) = await CreateResume(host, tokens.Access);
    var v = (await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["headline"] = "a" })).Version;
    var limited = await Tool(host, tokens.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = v, ["headline"] = "b" });
    Assert.Equal("rate_limited", limited.ErrorCode);
    Assert.InRange(limited.Body["error"]!["retryAfterSeconds"]!.GetValue<int>(), 1, 3600);
  }

  [Fact]
  public async Task RL02ReadsOverTheLimitAreRateLimitedPerUser()
  {
    using var host = Limited(containers);
    var alice = await Connect(host, await SignIn(host));
    for (var i = 0; i < 3; i++) Assert.False((await Tool(host, alice.Access, "list_resumes", new JsonObject())).IsError);
    Assert.Equal("rate_limited", (await Tool(host, alice.Access, "list_resumes", new JsonObject())).ErrorCode);
    var bob = await Connect(host, await SignIn(host));
    Assert.False((await Tool(host, bob.Access, "list_templates", new JsonObject())).IsError);
  }

  [Fact]
  public async Task LG01NoArgumentResultTokenOrCodeReachesTheLog()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var clientId = await RegisterClient(host);
    var (verifier, challenge) = Pkce();
    var parameters = AuthorizeParameters(clientId, challenge);
    Assert.Equal(204, (await Decide(user, parameters, "approve")).Code);
    using var second = await SecondPass(user, parameters);
    var code = RedirectQuery(second)["code"];
    var json = await TokenRequest(host, new Dictionary<string, string> { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = Redirect, ["client_id"] = clientId, ["code_verifier"] = verifier, ["resource"] = Resource });
    var (access, refresh) = (json["access_token"]!.ToString(), json["refresh_token"]!.ToString());

    const string marker = "MCP01-LOG-MARKER";
    var created = await Tool(host, access, "create_resume", Args($$"""
      { "title": "{{marker}} title", "templateId": "T2", "language": "en",
        "header": { "fullName": "{{marker}} name", "headline": "{{marker}}", "contacts": [{ "kind": "other", "text": "{{marker}}" }] },
        "sections": [{ "type": "entries", "title": "{{marker}}", "entries": [{ "title": "{{marker}}", "description": "{{marker}}" }] }] }
      """));
    var id = created.Body["resumeId"]!.ToString();
    var outline = await Outline(host, access, Guid.Parse(id));
    var section = outline["sections"]![0]!["sectionId"]!.ToString();
    var entry = outline["sections"]![0]!["summary"]!["entries"]![0]!["entryId"]!.ToString();
    var v = outline["version"]!.GetValue<long>();
    JsonObject W(JsonObject o) { o["resumeId"] = id; o["expectedVersion"] = v; return o; }
    async Task Call(string tool, JsonObject args) { var r = await Tool(host, access, tool, args); if (!r.IsError && r.Body["version"] is { } next) v = next.GetValue<long>(); }
    await Call("list_resumes", new JsonObject());
    await Call("list_templates", new JsonObject());
    await Call("get_section", new JsonObject { ["resumeId"] = id, ["sectionId"] = section });
    await Call("update_header", W(new JsonObject { ["headline"] = marker }));
    await Call("set_contacts", W(new JsonObject { ["contacts"] = new JsonArray(new JsonObject { ["kind"] = "other", ["text"] = marker }) }));
    await Call("add_section", W(new JsonObject { ["type"] = "list", ["title"] = marker, ["items"] = new JsonArray(marker) }));
    await Call("update_section", W(new JsonObject { ["sectionId"] = section, ["title"] = marker }));
    await Call("add_entry", W(new JsonObject { ["sectionId"] = section, ["entry"] = new JsonObject { ["title"] = marker } }));
    await Call("update_entry", W(new JsonObject { ["sectionId"] = section, ["entryId"] = entry, ["title"] = marker }));
    await Call("move_entry", W(new JsonObject { ["sectionId"] = section, ["entryId"] = entry, ["position"] = 0 }));
    await Call("replace_entries", W(new JsonObject { ["sectionId"] = section, ["entries"] = new JsonArray(new JsonObject { ["title"] = marker }) }));
    await Call("move_section", W(new JsonObject { ["sectionId"] = section, ["position"] = 0 }));
    await Call("remove_entry", W(new JsonObject { ["sectionId"] = section, ["entryId"] = entry }));
    await Call("remove_section", W(new JsonObject { ["sectionId"] = section }));
    await Call("update_header", W(new JsonObject { ["headline"] = new string('x', 300) + marker }));
    await TokenRequest(host, new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = clientId, ["resource"] = Resource });

    var entries = host.Logs.Entries.ToArray();
    Assert.NotEmpty(entries);
    foreach (var secret in new[] { marker, access, refresh, code, verifier })
      foreach (var e in entries)
      {
        Assert.False(e.Message.Contains(secret, StringComparison.Ordinal), $"{e.Category}: message discloses a secret");
        Assert.False(e.Exception.Contains(secret, StringComparison.Ordinal), $"{e.Category}: exception discloses a secret");
        Assert.All(e.Fields, f => Assert.False(f.Value.Contains(secret, StringComparison.Ordinal), $"{e.Category}.{f.Key} discloses a secret"));
      }
    var tools = entries.Where(e => e.Fields.Any(f => f.Key == "EventName" && f.Value == "mcp_tool")).ToArray();
    Assert.True(tools.Length >= 16, $"{tools.Length} tool log lines");
    Assert.All(tools, e => Assert.All(e.Fields.Select(f => f.Key), k => Assert.Contains(k, ToolLogFields)));
  }
}
