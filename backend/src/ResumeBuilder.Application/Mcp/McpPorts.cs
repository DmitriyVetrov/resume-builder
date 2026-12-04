namespace ResumeBuilder.Application.Mcp;

/// <summary>DD-MCP-29: per-element fingerprints of a resume version the MCP adapter served or wrote. Hashes only, never content.</summary>
public interface IFingerprintStore
{
  Task SaveAsync(Guid ownerId, Guid resumeId, long version, IReadOnlyDictionary<string, string> fingerprints, DateTimeOffset expiresAt, CancellationToken cancellationToken);
  Task<IReadOnlyDictionary<string, string>?> FindAsync(Guid ownerId, Guid resumeId, long version, DateTimeOffset now, CancellationToken cancellationToken);
  Task DeleteForOwnerAsync(Guid ownerId, CancellationToken cancellationToken);
}
