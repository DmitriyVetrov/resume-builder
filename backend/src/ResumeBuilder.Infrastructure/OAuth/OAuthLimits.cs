namespace ResumeBuilder.Infrastructure.OAuth;

/// <summary>DD-MCP-24: `oauth-register` per IP and `oauth-token` per client, per fixed hour.</summary>
public sealed record OAuthLimits(int RegisterPerHour = 20, int TokenPerHour = 60);
