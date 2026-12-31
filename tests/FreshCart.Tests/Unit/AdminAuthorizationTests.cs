using System.IdentityModel.Tokens.Jwt;
using FreshCart.Api.Common;
using FreshCart.Domain;
using FreshCart.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace FreshCart.Tests.Unit;

/// <summary>
/// Pins the claim contract the authorization policies depend on. The admin-403 bug lived exactly
/// here: the token said role=Admin, the policy asked for the role "Admin", and inbound claim
/// mapping had already renamed the claim to a WS-Federation URI, so no admin could ever pass.
/// </summary>
public sealed class AdminAuthorizationTests
{
    private const string SigningKey = "unit-test-signing-key-that-is-long-enough";

    private static IServiceProvider BuildProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SigningKey"] = SigningKey,
                ["Jwt:Issuer"] = "FreshCart",
                ["Jwt:Audience"] = "FreshCartClient",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddJwtAuthentication(configuration, new FakeEnvironment());
        return services.BuildServiceProvider();
    }

    private static JwtBearerOptions BearerOptions(IServiceProvider provider) =>
        provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

    [Fact]
    [Trait("Category", "Unit")]
    public void The_bearer_handler_keeps_the_short_claim_names_the_tokens_are_written_with()
    {
        var bearer = BearerOptions(BuildProvider());

        Assert.False(bearer.MapInboundClaims);
        Assert.Equal("role", bearer.TokenValidationParameters.RoleClaimType);
        Assert.Equal("sub", bearer.TokenValidationParameters.NameClaimType);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void An_admin_token_passes_the_role_check_and_a_customer_token_does_not()
    {
        var provider = BuildProvider();
        var bearer = BearerOptions(provider);
        var tokens = new TokenService(provider.GetRequiredService<IOptions<JwtOptions>>(), TimeProvider.System);

        var admin = User.Create("admin@freshcart.test", "hash", "Admin User", UserRole.Admin);
        var customer = User.Create("customer@freshcart.test", "hash", "Customer User", UserRole.Customer);

        var adminPrincipal = Validate(bearer, tokens.CreateAccessToken(admin).Value);
        var customerPrincipal = Validate(bearer, tokens.CreateAccessToken(customer).Value);

        Assert.True(adminPrincipal.IsInRole(nameof(UserRole.Admin)));
        Assert.False(customerPrincipal.IsInRole(nameof(UserRole.Admin)));

        // The endpoints read the user id from "sub"; mapping must not hide it either.
        Assert.Equal(admin.Id, adminPrincipal.UserId());
        Assert.Equal(customer.Id, customerPrincipal.UserId());
    }

    private static System.Security.Claims.ClaimsPrincipal Validate(JwtBearerOptions bearer, string token)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = bearer.MapInboundClaims };
        return handler.ValidateToken(token, bearer.TokenValidationParameters, out _);
    }

    private sealed class FakeEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName { get; set; } = "FreshCart.Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
