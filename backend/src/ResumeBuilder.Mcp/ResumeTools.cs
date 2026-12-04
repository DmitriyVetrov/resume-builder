using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ResumeBuilder.Application.Accounts;
using ResumeBuilder.Application.Mcp;
using ResumeBuilder.Application.Resumes;
using ResumeBuilder.Domain.Resumes;

namespace ResumeBuilder.Mcp;

/// <summary>DD-MCP-25: where `editorUrl` points.</summary>
public sealed record McpOptions(Uri PublicBase)
{
  public string EditorUrl(Guid resumeId) => $"{PublicBase.AbsoluteUri.TrimEnd('/')}/resumes/{resumeId}/edit";
}

/// <summary>The claims the `/mcp` endpoint puts on the request: the account and the granted scopes.</summary>
public static class McpClaims
{
  public const string Subject = "sub";
  public const string Scope = "scope";
  public const string Read = "resumes:read";
  public const string Write = "resumes:write";
}

/// <summary>DD-MCP-24: fixed-hour counters per user and kind. One instance today, as IMP-01's.</summary>
public sealed class McpRateCounter
{
  private readonly ConcurrentDictionary<string, (DateTimeOffset Start, int Count)> counts = new(StringComparer.Ordinal);

  public int? Hit(string key, DateTimeOffset now, int limit)
  {
    var window = TimeSpan.FromHours(1);
    foreach (var pair in counts) if (now - pair.Value.Start >= window) counts.TryRemove(pair.Key, out _);
    var current = counts.AddOrUpdate(key, (now, 1), (_, old) => now - old.Start >= window ? (now, 1) : (old.Start, old.Count + 1));
    return current.Count <= limit ? null : Math.Max(1, (int)Math.Ceiling((current.Start + window - now).TotalSeconds));
  }
}

/// <summary>
/// ADR-056 §4: the tools over <see cref="IResumeUseCases"/>, so validation, ownership, version checks, idempotency
/// records and limits are the editor's own. Writes are read-modify-write with the rebase rule of DD-MCP-06/DD-MCP-29.
/// Logs carry tool name, status, duration, version and the user ID only (DD-MCP-14).
/// </summary>
public sealed class ResumeTools(IResumeUseCases resumes, IFingerprintStore fingerprints, IClock clock, McpTemplates templates, McpOptions options,
  McpLimits limits, McpRateCounter counter, ILogger<ResumeTools> logger)
{
  private static readonly Action<ILogger, string, string, string, double, long, string, Exception?> ToolLog =
    LoggerMessage.Define<string, string, string, double, long, string>(LogLevel.Information, new EventId(70), "{EventName} {Tool} {Status} {ElapsedMs} {Version} {UserId}");
  private static readonly TimeSpan FingerprintLifetime = TimeSpan.FromHours(24);
  private static readonly HashSet<string> ReadTools = new(StringComparer.Ordinal) { "list_resumes", "get_resume_outline", "get_section", "list_templates" };
  private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

  public async Task<CallToolResult> CallAsync(ClaimsPrincipal? user, string name, JsonElement arguments, CancellationToken cancellationToken)
  {
    var start = Stopwatch.GetTimestamp();
    var status = "ok";
    long version = 0;
    var owner = Guid.TryParse(user?.FindFirst(McpClaims.Subject)?.Value, out var id) ? id : Guid.Empty;
    try
    {
      if (owner == Guid.Empty) throw new ToolException(new ToolError("forbidden", "Not signed in."));
      var write = DocumentOperations.WriteTools.Contains(name);
      if (!write && !ReadTools.Contains(name)) throw new ToolException(new ToolError("not_found", "No tool with this name."));
      var scopes = user!.FindAll(McpClaims.Scope).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
      if (write ? !scopes.Contains(McpClaims.Write) : scopes.Count == 0)
        throw new ToolException(new ToolError("forbidden", "This connection may only read resumes. Reconnect and allow changes to edit them."));
      if (counter.Hit($"{(write ? "w" : "r")}:{owner:N}", clock.UtcNow, write ? limits.WritePerHour : limits.ReadPerHour) is { } wait)
        throw new ToolException(new ToolError("rate_limited", $"Too many calls. Retry in {wait} seconds.", RetryAfterSeconds: wait));
      var result = name switch
      {
        "list_resumes" => await ListResumes(owner, arguments, cancellationToken),
        "list_templates" => ListTemplates(),
        "get_resume_outline" => await Outline(owner, arguments, cancellationToken),
        "get_section" => await GetSection(owner, arguments, cancellationToken),
        "create_resume" => await Create(owner, arguments, cancellationToken),
        _ => await Write(owner, name, arguments, cancellationToken),
      };
      version = result["version"] is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;
      var text = result.ToJsonString(Web);
      return new CallToolResult
      {
        Content = [new TextContentBlock { Text = text }],
        StructuredContent = write ? JsonSerializer.Deserialize<JsonElement>(text) : null,
      };
    }
    catch (ToolException error)
    {
      status = error.Error.Code;
      var body = new JsonObject { ["code"] = error.Error.Code, ["message"] = error.Error.Message };
      if (error.Error.Path is not null) body["path"] = error.Error.Path;
      if (error.Error.RetryAfterSeconds is { } seconds) body["retryAfterSeconds"] = seconds;
      return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = new JsonObject { ["error"] = body }.ToJsonString(Web) }] };
    }
    finally
    {
      ToolLog(logger, "mcp_tool", name.Length <= 64 ? name : "unknown", status, Stopwatch.GetElapsedTime(start).TotalMilliseconds, version, owner.ToString("N"), null);
    }
  }

  // ---------------------------------------------------------------- reads

  private async Task<JsonObject> ListResumes(Guid owner, JsonElement arguments, CancellationToken cancellationToken)
  {
    ListPosition? after = null;
    if (Str(arguments, "cursor") is { Length: > 0 } cursor)
      after = PageCursor.Decode(cursor, owner, ResumeUseCases.ResumeListQuery(ResumeListState.Active)) ?? throw new ToolException(ToolError.Validation("cursor", "not a cursor from list_resumes"));
    var page = await resumes.ListAsync(owner, ResumeListState.Active, 50, after, cancellationToken);
    return new JsonObject
    {
      ["items"] = new JsonArray([.. page.Items.Select(r => (JsonNode)new JsonObject { ["resumeId"] = r.Id.ToString(), ["title"] = r.Title, ["templateId"] = r.TemplateId, ["updatedAt"] = ResumeRepresentation.Stamp(r.UpdatedAt) })]),
      ["nextCursor"] = page.NextCursor,
    };
  }

  private JsonObject ListTemplates() => new()
  {
    ["templates"] = new JsonArray([.. templates.Root.GetProperty("templates").EnumerateArray().Select(t => (JsonNode)new JsonObject
    {
      ["templateId"] = t.GetProperty("templateId").GetString(),
      ["name"] = t.GetProperty("name").GetString(),
      ["description"] = t.GetProperty("description").GetString(),
      ["columns"] = t.GetProperty("columns").GetInt32(),
      ["sidebar"] = t.GetProperty("sidebar").ValueKind == JsonValueKind.String ? t.GetProperty("sidebar").GetString() : null,
      ["accents"] = JsonNode.Parse(t.GetProperty("accents").GetRawText()),
    })]),
  };

  private async Task<ResumeAggregate> Find(Guid owner, JsonElement arguments, CancellationToken cancellationToken)
  {
    if (!Guid.TryParse(Str(arguments, "resumeId"), out var id)) throw new ToolException(ToolError.NotFound("resume"));
    return await resumes.GetAsync(owner, id, cancellationToken) ?? throw new ToolException(new ToolError("not_found", "No resume with this ID."));
  }

  private Task Remember(Guid owner, ResumeAggregate resume, CancellationToken cancellationToken) =>
    fingerprints.SaveAsync(owner, resume.Id, resume.Version, Fingerprints.Of(resume.Document), clock.UtcNow + FingerprintLifetime, cancellationToken);

  private async Task<JsonObject> Outline(Guid owner, JsonElement arguments, CancellationToken cancellationToken)
  {
    var resume = await Find(owner, arguments, cancellationToken);
    await Remember(owner, resume, cancellationToken);
    var outline = Projections.Outline(resume.Version, resume.Document);
    outline["resumeId"] = resume.Id.ToString();
    outline["editorUrl"] = options.EditorUrl(resume.Id);
    return outline;
  }

  private async Task<JsonObject> GetSection(Guid owner, JsonElement arguments, CancellationToken cancellationToken)
  {
    var resume = await Find(owner, arguments, cancellationToken);
    var section = resume.Document.Sections.FirstOrDefault(s => string.Equals(s.Id, Str(arguments, "sectionId"), StringComparison.OrdinalIgnoreCase))
      ?? throw new ToolException(ToolError.NotFound("section"));
    await Remember(owner, resume, cancellationToken);
    var projection = Projections.Section(section);
    projection["version"] = resume.Version;
    return projection;
  }

  // ---------------------------------------------------------------- writes

  private async Task<JsonObject> Create(Guid owner, JsonElement arguments, CancellationToken cancellationToken)
  {
    var change = DocumentOperations.Create(arguments, templates, () => Guid.CreateVersion7(clock.UtcNow));
    if (DocumentOperations.Validate(change.Document) is { } invalid) throw new ToolException(invalid);
    var outcome = await resumes.CreateAsync(Keyed(owner, "POST", "/api/v1/resumes", change.Document), new CreateFromDocument(change.Document, null), cancellationToken);
    if (outcome.Failure is { } failure) throw new ToolException(Map(failure));
    var resume = outcome.Resume!;
    await Remember(owner, resume, cancellationToken);
    return Result(resume.Id, resume.Version, [], change.Created);
  }

  private async Task<JsonObject> Write(Guid owner, string tool, JsonElement arguments, CancellationToken cancellationToken)
  {
    var resume = await Find(owner, arguments, cancellationToken);
    if (resume.DeletedAt is not null) throw new ToolException(new ToolError("trashed", "This resume is in the trash. Restore it in the editor first."));
    if (!arguments.TryGetProperty("expectedVersion", out var expectedValue) || !expectedValue.TryGetInt64(out var expected))
      throw new ToolException(ToolError.Validation("expectedVersion", "required: the version from get_resume_outline"));
    var change = DocumentOperations.Apply(tool, resume.Document, arguments, () => Guid.CreateVersion7(clock.UtcNow));
    if (expected != resume.Version)
    {
      var baseline = await fingerprints.FindAsync(owner, resume.Id, expected, clock.UtcNow, cancellationToken);
      if (!Fingerprints.CanRebase(baseline, resume.Document, change.Targets)) throw new ToolException(ToolError.Conflict);
    }
    if (DocumentOperations.Validate(change.Document) is { } invalid) throw new ToolException(invalid);
    await resumes.EnsureAgentSnapshotAsync(owner, resume.Id, cancellationToken);
    var outcome = await resumes.ReplaceDocumentAsync(Keyed(owner, "PUT", $"/api/v1/resumes/{resume.Id}/document", change.Document), resume.Id, change.Document,
      new IfMatchValue(IfMatchKind.Version, resume.Version), cancellationToken);
    if (outcome.Failure is { } failure) throw new ToolException(Map(failure));
    var written = outcome.Resume!;
    await Remember(owner, written, cancellationToken);
    return Result(written.Id, written.Version, outcome.Write?.Warnings ?? [], change.Created);
  }

  /// <summary>DD-MCP-07: a new key per call; retry safety comes from `expectedVersion`.</summary>
  private static KeyedRequest Keyed(Guid owner, string method, string path, ResumeDocument document) =>
    new(owner, Guid.NewGuid(), RequestHash.Compute(method, path, Encoding.UTF8.GetBytes(ResumeDocumentWriter.ToJson(document))));

  private JsonObject Result(Guid id, long version, IReadOnlyList<DocumentWarning> warnings, IReadOnlyList<CreatedId> created)
  {
    var result = new JsonObject
    {
      ["resumeId"] = id.ToString(),
      ["version"] = version,
      ["warnings"] = new JsonArray([.. warnings.Select(w => (JsonNode)new JsonObject { ["path"] = DocumentOperations.ToolPath(w.JsonPointer), ["code"] = w.Code })]),
      ["editorUrl"] = options.EditorUrl(id),
    };
    if (created.Count > 0)
      result["createdIds"] = new JsonArray([.. created.Select(c =>
      {
        var item = new JsonObject { ["kind"] = c.Kind, ["id"] = c.Id };
        if (c.SectionId is not null) item["sectionId"] = c.SectionId;
        return (JsonNode)item;
      })]);
    return result;
  }

  private static ToolError Map(ResumeFailure failure) => failure.Kind switch
  {
    ResumeFailureKind.NotFound => new ToolError("not_found", "No resume with this ID."),
    ResumeFailureKind.Trashed => new ToolError("trashed", "This resume is in the trash. Restore it in the editor first."),
    ResumeFailureKind.LimitReached => new ToolError("limit_reached", $"The account already has {ResumeLimits.ResumesPerUser} resumes. Delete one in the editor first."),
    ResumeFailureKind.VersionMismatch => ToolError.Conflict,
    ResumeFailureKind.Validation when failure.Issues is [var issue, ..] => ToolError.Validation(DocumentOperations.ToolPath(issue.JsonPointer), $"not a valid value ({issue.Code})"),
    _ => new ToolError("unavailable", "The change could not be saved. Try again."),
  };

  private static string? Str(JsonElement value, string name) =>
    value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
