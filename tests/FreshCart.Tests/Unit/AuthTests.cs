using System.IdentityModel.Tokens.Jwt;
using FreshCart.Domain;
using FreshCart.Infrastructure.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace FreshCart.Tests.Unit;

public sealed class AuthTests
{
    private static TokenService NewTokenService(int accessMinutes = 15) => new(
        Options.Create(new JwtOptions
        {
            Issuer = "FreshCart",
            Audience = "FreshCartClient",
            SigningKey = "unit-test-signing-key-that-is-long-enough",
            AccessTokenMinutes = accessMinutes,
            RefreshTokenDays = 7,
        }),
        TimeProvider.System);

    private static User NewUser() =>
        User.Create("ahmed@example.com", "hash", "Ahmed Sobhi");

    [Fact]
    [Trait("Category", "Unit")]
    public void The_access_token_carries_the_user_id_and_role()
    {
        var service = NewTokenService();
        var user = NewUser();

        var token = service.CreateAccessToken(user);
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(token.Value);

        Assert.Equal(user.Id.ToString(), parsed.Claims.Single(c => c.Type == JwtRegisteredClaimNames.Sub).Value);
        Assert.Contains(parsed.Claims, c => c.Type == "role" && c.Value == nameof(UserRole.Customer));
        Assert.Equal("FreshCart", parsed.Issuer);
        Assert.Equal("FreshCartClient", parsed.Audiences.Single());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void The_access_token_expires_after_the_configured_minutes()
    {
        var service = NewTokenService(accessMinutes: 15);

        var token = service.CreateAccessToken(NewUser());

        var lifetime = token.ExpiresAt - DateTimeOffset.UtcNow;
        Assert.InRange(lifetime.TotalMinutes, 14.5, 15.5);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Refresh_tokens_are_random_and_stored_only_as_a_stable_hash()
    {
        var service = NewTokenService();

        string first = service.CreateRefreshToken();
        string second = service.CreateRefreshToken();

        Assert.NotEqual(first, second);
        Assert.Equal(64, first.Length);
        Assert.Equal(service.HashRefreshToken(first), service.HashRefreshToken(first));
        Assert.NotEqual(service.HashRefreshToken(first), service.HashRefreshToken(second));
        Assert.Equal(64, service.HashRefreshToken(first).Length);
        Assert.DoesNotContain(first, service.HashRefreshToken(first), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Passwords_are_hashed_and_verified()
    {
        var hasher = new AspNetPasswordHasher();

        string hash = hasher.Hash("Str0ngPass!");

        Assert.NotEqual("Str0ngPass!", hash);
        Assert.True(hasher.Verify(hash, "Str0ngPass!"));
        Assert.False(hasher.Verify(hash, "wrong-password"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void The_same_password_hashes_differently_every_time()
    {
        var hasher = new AspNetPasswordHasher();

        Assert.NotEqual(hasher.Hash("Str0ngPass!"), hasher.Hash("Str0ngPass!"));
    }
}
