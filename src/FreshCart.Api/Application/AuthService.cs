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
        var email = request.Email.Trim().ToLowerInvariant();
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
        var email = request.Email.Trim().ToLowerInvariant();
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
        var hash = tokenService.HashRefreshToken(refreshToken);
        var stored = await dbContext.RefreshTokens.SingleOrDefaultAsync(token => token.TokenHash == hash, ct);
        var now = timeProvider.GetUtcNow();

        if (stored is null || !stored.IsActive(now))
        {
            return (null, ProblemCodes.InvalidToken);
        }

        var user = await dbContext.Users.SingleOrDefaultAsync(candidate => candidate.Id == stored.UserId, ct);
        if (user is null)
        {
            return (null, ProblemCodes.InvalidToken);
        }

        var raw = tokenService.CreateRefreshToken();
        var replacement = RefreshToken.Issue(user.Id, tokenService.HashRefreshToken(raw), tokenService.RefreshTokenExpiry());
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

    /// <summary>Idempotent by design: an unknown or already revoked token is still a 204.</summary>
    public async Task LogoutAsync(string refreshToken, CancellationToken ct)
    {
        var hash = tokenService.HashRefreshToken(refreshToken);
        var stored = await dbContext.RefreshTokens.SingleOrDefaultAsync(token => token.TokenHash == hash, ct);
        if (stored is null || stored.RevokedAt is not null)
        {
            return;
        }

        stored.Revoke(timeProvider.GetUtcNow());
        await dbContext.SaveChangesAsync(ct);
    }

    public async Task<UserResponse?> GetMeAsync(Guid userId, CancellationToken ct)
    {
        var user = await dbContext.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == userId, ct);
        return user is null ? null : ToResponse(user);
    }

    private async Task<AuthResult> IssueTokensAsync(User user, CancellationToken ct)
    {
        var raw = tokenService.CreateRefreshToken();
        dbContext.RefreshTokens.Add(RefreshToken.Issue(user.Id, tokenService.HashRefreshToken(raw), tokenService.RefreshTokenExpiry()));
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
