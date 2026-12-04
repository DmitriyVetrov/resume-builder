using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ResumeBuilder.Api.Tests;

/// <summary>P14 AC-P14-02: the routes the API maps under /api/v1 and the contract's operations are the same set, both ways.</summary>
[Collection("P07")]
public sealed partial class P14ContractDriftTests(P07Containers containers)
{
  private static readonly string[] Methods = ["get", "put", "post", "delete", "patch", "head", "options"];

  [Fact]
  public void CD01TheRouteTableUnderApiV1IsTheContract()
  {
    var contract = ContractOperations(P07Contract.Root);
    Assert.True(contract.Count >= 35, $"the contract lists {contract.Count} operations");
    using var host = new P07Host(containers);
    _ = host.Server;
    var routed = RoutedOperations(host.Services.GetRequiredService<EndpointDataSource>());
    var (unmapped, undeclared) = Compare(contract, routed);
    Assert.True(unmapped.Count == 0 && undeclared.Count == 0,
      $"contract operations without a route: [{string.Join(", ", unmapped)}]; routes without a contract operation: [{string.Join(", ", undeclared)}]");
  }

  [Fact]
  public void CD02TheComparisonReportsBothDirections()
  {
    var contract = ContractOperations(P07Contract.Root);
    var routed = new HashSet<string>(contract) { "POST /resumes/{}/publish" };
    routed.Remove("GET /resumes/{}");
    var (unmapped, undeclared) = Compare(contract, routed);
    Assert.Equal(["GET /resumes/{}"], unmapped);
    Assert.Equal(["POST /resumes/{}/publish"], undeclared);
    Assert.Equal("GET /resumes/{}/photo/master", Normalise("GET", "/resumes/{resumeId:guid}/photo/master"));
  }

  internal static HashSet<string> ContractOperations(JsonNode root)
  {
    Assert.Equal("/api/v1", root["servers"]![0]!["url"]!.GetValue<string>());
    var operations = new HashSet<string>();
    foreach (var (path, item) in root["paths"]!.AsObject())
      foreach (var method in Methods)
        if (item![method] is not null) operations.Add(Normalise(method, path));
    return operations;
  }

  internal static HashSet<string> RoutedOperations(EndpointDataSource source)
  {
    var operations = new HashSet<string>();
    foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
    {
      var raw = "/" + (endpoint.RoutePattern.RawText ?? "").Trim('/');
      if (!raw.StartsWith("/api/v1/", StringComparison.Ordinal)) continue;
      var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
      Assert.True(methods is { Count: > 0 }, $"{raw} answers every method");
      foreach (var method in methods!) operations.Add(Normalise(method, raw["/api/v1".Length..]));
    }
    return operations;
  }

  internal static (List<string> Unmapped, List<string> Undeclared) Compare(HashSet<string> contract, HashSet<string> routed) =>
    ([.. contract.Except(routed).Order(StringComparer.Ordinal)], [.. routed.Except(contract).Order(StringComparer.Ordinal)]);

  internal static string Normalise(string method, string path) => $"{method.ToUpperInvariant()} {Parameter().Replace(path, "{}")}";

  [GeneratedRegex(@"\{[^}]+\}")]
  private static partial Regex Parameter();
}
