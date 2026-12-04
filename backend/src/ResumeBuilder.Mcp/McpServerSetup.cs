using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace ResumeBuilder.Mcp;

/// <summary>
/// ADR-056 §2, DD-MCP-03: the MCP server on the official SDK, Streamable HTTP and stateless. `tools/list` serves
/// `contracts/mcp/tools.json` as it is (DD-MCP-04); instructions and the one prompt come from the same file.
/// </summary>
public static class McpServerSetup
{
  public static IServiceCollection AddResumiserMcp(this IServiceCollection services, McpOptions options)
  {
    var catalogue = McpCatalogue.Load();
    services.AddSingleton(catalogue);
    services.AddSingleton(McpTemplates.Load());
    services.AddSingleton(options);
    services.AddSingleton<McpRateCounter>();
    services.AddSingleton<ResumeTools>();
    var tools = catalogue.Tools.Select(t => JsonSerializer.Deserialize<Tool>(t!.ToJsonString(), McpJsonUtilities.DefaultOptions)!).ToList();
    var info = catalogue.Root["serverInfo"]!;
    var prompt = catalogue.Root["prompts"]![0]!;
    services.AddMcpServer(server =>
      {
        server.ServerInfo = new Implementation { Name = info["name"]!.GetValue<string>(), Title = info["title"]!.GetValue<string>(), Version = info["version"]!.GetValue<string>() };
        server.ServerInstructions = catalogue.Instructions;
      })
      .WithHttpTransport(transport => transport.Stateless = true)
      .WithListToolsHandler((_, _) => ValueTask.FromResult(new ListToolsResult { Tools = tools }))
      .WithCallToolHandler(async (request, cancellationToken) =>
      {
        var arguments = JsonSerializer.SerializeToElement(request.Params?.Arguments ?? new Dictionary<string, JsonElement>(), McpJsonUtilities.DefaultOptions);
        return await request.Services!.GetRequiredService<ResumeTools>().CallAsync(request.User, request.Params?.Name ?? "", arguments, cancellationToken);
      })
      .WithListPromptsHandler((_, _) => ValueTask.FromResult(new ListPromptsResult
      {
        Prompts =
        [
          new Prompt
          {
            Name = prompt["name"]!.GetValue<string>(),
            Title = prompt["title"]!.GetValue<string>(),
            Description = prompt["description"]!.GetValue<string>(),
            Arguments = [.. prompt["arguments"]!.AsArray().Select(a => new PromptArgument { Name = a!["name"]!.GetValue<string>(), Description = a["description"]!.GetValue<string>(), Required = a["required"]!.GetValue<bool>() })],
          },
        ],
      }))
      .WithGetPromptHandler((request, _) =>
      {
        if (request.Params?.Name != prompt["name"]!.GetValue<string>()) throw new McpProtocolException("Unknown prompt.", McpErrorCode.InvalidParams);
        var template = request.Params.Arguments is { } given && given.TryGetValue("template", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var text = prompt["text"]!.GetValue<string>().Replace("{template}", template is { Length: > 0 and <= 8 } ? template : "the user picks", StringComparison.Ordinal);
        return ValueTask.FromResult(new GetPromptResult
        {
          Description = prompt["description"]!.GetValue<string>(),
          Messages = [new PromptMessage { Role = Role.User, Content = new TextContentBlock { Text = text } }],
        });
      });
    return services;
  }
}
