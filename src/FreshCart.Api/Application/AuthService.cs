using FreshCart.Api.Common;
using FreshCart.Api.Contracts;
using FreshCart.Domain;
using FreshCart.Infrastructure.Persistence;
using FreshCart.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FreshCart.Api.Application;

public sealed record AuthResult(AuthResponse Response);

public sealed class AuthService(
    AppDbContext dbContext,
    IPasswordHasher passwordHasher,
    TokenService tokenService,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider timeProvider)
{
    private readonly JwtOptions _jwtOptions = jwtOptions.Value;

    public async Task<(AuthResult? Result, string? Error)> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        string email = request.Email.Trim().ToLowerInvariant();
        if (await dbContext.Users.AnyAsync(user => user.Email == email, ct))
        {
            return (null, ProblemCodes.DuplicateEmail);
        }

        var user = User.Create(email, passwordHasher.Hash(request.Password), request.FullName);
        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync(ct);

        return (await IssueTokensAsync(user, ct), null);
    }

    public async Task<(AuthResult? Result, string? Error)> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        string email = request.Email.Trim().ToLowerInvariant();
        var user = await dbContext.Users.SingleOrDefaultAsync(candidate => candidate.Email == email, ct);

        // One message and one code for "no such user" and "wrong password": no account oracle.
        if (user is null || !passwordHasher.Verify(user.PasswordHash, request.Password))
        {
            return (null, ProblemCodes.InvalidCredentials);
        }

        return (await IssueTokensAsync(user, ct), null);
    }

    /// <summary>
    /// Rotates the refresh token: the presented one is revoked and replaced in the same save, so
    /// a replayed token finds nothing active (docs/api-contract.md section 5.3).
    /// </summary>
    public async Task<(AuthResult? Result, string? Error)> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        string hash = tokenService.HashRefreshToken(refreshToken);
        var stored = await dbContext.RefreshTokens.SingleOrDefaultAsync(token => token.TokenHash == hash, ct);
        var now = timeProvider.GetUtcNow();

        if (stored is null)
        {
            return (null, ProblemCodes.InvalidToken);
        }

        if (!stored.IsActive(now))
        {
            // A token that was already rotated away has come back: either it was stolen or the
            // client is replaying. Both are treated as theft - the whole family dies, so the
            // attacker's copy stops working and the real user simply logs in again.
            await RevokeFamilyAsync(stored.FamilyId, now, ct);
            return (null, ProblemCodes.InvalidToken);
        }

        var user = await dbContext.Users.SingleOrDefaultAsync(candidate => candidate.Id == stored.UserId, ct);
        if (user is null)
        {
            return (null, ProblemCodes.InvalidToken);
        }

        string raw = tokenService.CreateRefreshToken();
        var replacement = RefreshToken.Issue(
            user.Id, tokenService.HashRefreshToken(raw), tokenService.RefreshTokenExpiry(), stored.FamilyId);
        dbContext.RefreshTokens.Add(replacement);
        stored.Revoke(now, replacement.Id);
        await dbContext.SaveChangesAsync(ct);

        var access = tokenService.CreateAccessToken(user);
        return (new AuthResult(new AuthResponse(
            access.Value,
            raw,
            "Bearer",
            _jwtOptions.AccessTokenMinutes * 60,
            ToResponse(user))), null);
    }

    /// <summary>
    /// Idempotent by design: an unknown or already revoked token is still a 204. Logging out ends
    /// the whole session, so every active token in the family is revoked, not just the one sent.
    /// </summary>
    public async Task LogoutAsync(string refreshToken, CancellationToken ct)
    {
        string hash = tokenService.HashRefreshToken(refreshToken);
        var stored = await dbContext.RefreshTokens.SingleOrDefaultAsync(token => token.TokenHash == hash, ct);
        if (stored is null)
        {
            return;
        }

        await RevokeFamilyAsync(stored.FamilyId, timeProvider.GetUtcNow(), ct);
    }

    /// <summary>Kills every token in one session chain. Safe to call twice.</summary>
    private async Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken ct)
    {
        var active = await dbContext.RefreshTokens
            .Where(token => token.FamilyId == familyId && token.RevokedAt == null)
            .ToListAsync(ct);

        if (active.Count == 0)
        {
            return;
        }

        foreach (var token in active)
        {
            token.Revoke(now);
        }

        await dbContext.SaveChangesAsync(ct);
    }

    public async Task<UserResponse?> GetMeAsync(Guid userId, CancellationToken ct)
    {
        var user = await dbContext.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == userId, ct);
        return user is null ? null : ToResponse(user);
    }

    private async Task<AuthResult> IssueTokensAsync(User user, CancellationToken ct)
    {
        string raw = tokenService.CreateRefreshToken();
        dbContext.RefreshTokens.Add(RefreshToken.Issue(
            user.Id, tokenService.HashRefreshToken(raw), tokenService.RefreshTokenExpiry(), Guid.CreateVersion7()));
        await dbContext.SaveChangesAsync(ct);

        var access = tokenService.CreateAccessToken(user);
        return new AuthResult(new AuthResponse(
            access.Value,
            raw,
            "Bearer",
            _jwtOptions.AccessTokenMinutes * 60,
            ToResponse(user)));
    }

    private static UserResponse ToResponse(User user) =>
        new(user.Id, user.Email, user.FullName, user.Role.ToString(), user.CreatedAt);
}
