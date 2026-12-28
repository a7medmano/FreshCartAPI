namespace FreshCart.Domain;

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

    /// <summary>
    /// One login session's chain of rotated tokens. Every reuse of a token in the chain revokes
    /// the whole family, which is how a stolen refresh token is contained: the thief's replay
    /// kills the victim's session too, so the victim logs in again and the thief is locked out.
    /// </summary>
    public Guid FamilyId { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public static RefreshToken Issue(Guid userId, string tokenHash, DateTimeOffset expiresAt, Guid familyId) =>
        new() { UserId = userId, TokenHash = tokenHash, ExpiresAt = expiresAt, FamilyId = familyId };

    public void Revoke(DateTimeOffset now, Guid? replacedByTokenId = null)
    {
        RevokedAt ??= now;
        ReplacedByTokenId ??= replacedByTokenId;
    }
}
