namespace ResumeBuilder.Mcp;

/// <summary>A tool failure as the model sees it (tool-catalogue.md, "Errors"). Never carries submitted text.</summary>
public sealed record ToolError(string Code, string Message, string? Path = null, int? RetryAfterSeconds = null)
{
  public static ToolError Validation(string path, string message) => new("validation", $"{path}: {message}", path);
  public static ToolError NotFound(string kind) => new("not_found", $"No {kind} with this ID in this resume.");
  public static readonly ToolError Conflict = new("conflict", "The resume changed since your last read in a way that affects this change. Call get_resume_outline and retry with its version.");
}

public sealed class ToolException(ToolError error) : Exception(error.Message)
{
  public ToolError Error { get; } = error;
}
