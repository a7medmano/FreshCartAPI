using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FreshCart.Tests.Integration;

/// <summary>
/// Proves the auth rate limiter is wired (docs/requirements.md SYS-04) without needing a database:
/// the limit is checked before the endpoint reaches persistence.
/// </summary>
public sealed class RateLimitTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public async Task The_third_login_attempt_inside_a_minute_is_rejected()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Database:Provider"] = "SqlServer",
                    ["ConnectionStrings:Default"] = "Server=127.0.0.1,1;Database=RateLimit;User Id=sa;Password=NotUsed1!;Connect Timeout=1;TrustServerCertificate=True",
                    ["Jwt:SigningKey"] = "rate-limit-test-signing-key-long-enough",
                    ["RateLimit:AuthPermitPerMinute"] = "2",
                    ["Seed:Enabled"] = "false",
                }));
        });

        using var client = factory.CreateClient();
        var body = new { email = "nobody@freshcart.test", password = "Str0ngPass!" };

        var first = await client.PostAsJsonAsync("/api/v1/auth/login", body);
        var second = await client.PostAsJsonAsync("/api/v1/auth/login", body);
        var third = await client.PostAsJsonAsync("/api/v1/auth/login", body);

        // The first two reach the endpoint (which fails on the unreachable database); the third
        // never gets there. What matters is that the limiter runs before the endpoint.
        Assert.NotEqual(HttpStatusCode.TooManyRequests, first.StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.True(third.Headers.Contains("Retry-After"));
    }
}
