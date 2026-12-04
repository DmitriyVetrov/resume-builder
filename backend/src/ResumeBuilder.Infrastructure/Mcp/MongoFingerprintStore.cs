using MongoDB.Bson;
using MongoDB.Driver;
using ResumeBuilder.Application.Mcp;

namespace ResumeBuilder.Infrastructure.Mcp;

/// <summary>DD-MCP-29: `{ownerId, resumeId, version}` → element hashes, kept 24 hours. Keys hold dots and colons, so they are stored as pairs.</summary>
public sealed class MongoFingerprintStore(string connection) : IFingerprintStore
{
  private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
  private readonly IMongoCollection<BsonDocument> rows = new MongoClient(connection).GetDatabase("resumebuilder").WithWriteConcern(WriteConcern.WMajority).GetCollection<BsonDocument>("mcp_fingerprints");

  private static string Id(Guid ownerId, Guid resumeId, long version) => $"{ownerId}:{resumeId}:{version}";

  public Task SaveAsync(Guid ownerId, Guid resumeId, long version, IReadOnlyDictionary<string, string> fingerprints, DateTimeOffset expiresAt, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(fingerprints);
    var row = new BsonDocument
    {
      ["_id"] = Id(ownerId, resumeId, version),
      ["ownerId"] = ownerId.ToString(),
      ["resumeId"] = resumeId.ToString(),
      ["version"] = version,
      ["pairs"] = new BsonArray(fingerprints.Select(p => new BsonArray { p.Key, p.Value })),
      ["expiresAt"] = expiresAt.UtcDateTime,
    };
    return rows.ReplaceOneAsync(F.Eq("_id", row["_id"]), row, new ReplaceOptions { IsUpsert = true }, cancellationToken);
  }

  public async Task<IReadOnlyDictionary<string, string>?> FindAsync(Guid ownerId, Guid resumeId, long version, DateTimeOffset now, CancellationToken cancellationToken)
  {
    var row = await rows.Find(F.Eq("_id", Id(ownerId, resumeId, version)) & F.Eq("ownerId", ownerId.ToString()) & F.Gt("expiresAt", now.UtcDateTime)).FirstOrDefaultAsync(cancellationToken);
    return row?["pairs"].AsBsonArray.Select(p => p.AsBsonArray).ToDictionary(p => p[0].AsString, p => p[1].AsString, StringComparer.Ordinal);
  }

  public Task DeleteForOwnerAsync(Guid ownerId, CancellationToken cancellationToken) => rows.DeleteManyAsync(F.Eq("ownerId", ownerId.ToString()), cancellationToken);
}
