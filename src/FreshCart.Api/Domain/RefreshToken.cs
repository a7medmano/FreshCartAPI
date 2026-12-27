namespace FreshCart.Api.Domain;

/// <summary>
/// A single-use refresh token. Only the SHA-256 hash is stored; the raw token exists only in
/// the response that created it (docs/architecture.md D3).
/// </summary>
public sealed class RefreshToken : AuditableEntity
{
    private RefreshToken()
    {
    }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; } = null!;

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public Guid? ReplacedByTokenId { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public static RefreshToken Issue(Guid userId, string tokenHash, DateTimeOffset expiresAt) =>
        new() { UserId = userId, TokenHash = tokenHash, ExpiresAt = expiresAt };

    public void Revoke(DateTimeOffset now, Guid? replacedByTokenId = null)
    {
        RevokedAt ??= now;
        ReplacedByTokenId ??= replacedByTokenId;
    }
}
