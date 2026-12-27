using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace FreshCart.Tests;

/// <summary>
/// Boots the real HTTP pipeline in memory. The connection string is a placeholder: Phase 1
/// tests never touch a database, and Phase 2 replaces this with a real container per run.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Database:Provider"] = "SqlServer",
                ["ConnectionStrings:Default"] =
                    "Server=127.0.0.1,1433;Database=FreshCartTests;User Id=sa;" +
                    "Password=NotUsedByThisTest1!;TrustServerCertificate=True;Encrypt=False",
                ["Jwt:SigningKey"] = "test-signing-key-that-is-definitely-long-enough",
                ["Seed:Enabled"] = "false",
            }));
    }
}
