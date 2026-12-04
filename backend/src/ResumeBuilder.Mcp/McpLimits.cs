namespace ResumeBuilder.Mcp;

/// <summary>DD-MCP-24: `mcp-read` and `mcp-write` per user per fixed hour.</summary>
public sealed record McpLimits(int ReadPerHour = 600, int WritePerHour = 120);
