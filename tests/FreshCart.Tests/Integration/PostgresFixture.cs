using FreshCart.Domain;
using FreshCart.Infrastructure.Persistence;
using FreshCart.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace FreshCart.Tests.Integration;

/// <summary>
/// Builds a throwaway PostgreSQL database, applies the real migrations to it, seeds the minimum
/// data, and boots the API against it. The server comes from <c>TEST_DATABASE_CONNECTION</c>
/// (the CI Postgres service, or any Postgres you point it at); without it the integration tests
/// report as skipped rather than passing quietly.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string ConnectionVariable = "TEST_DATABASE_CONNECTION";
    public const string AdminEmail = "integration-admin@freshcart.test";
    public const string AdminPassword = "IntegrationAdmin1!";
    public const string SandboxSecret = "integration-sandbox-secret";

    private string? _adminConnectionString;
    private string _databaseName = string.Empty;

    public bool Available { get; private set; }

    public string ConnectionString { get; private set; } = string.Empty;

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _adminConnectionString = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(_adminConnectionString))
        {
            return;
        }

        _databaseName = ("freshcart_test_" + Guid.NewGuid().ToString("N"))[..40];

        await using (var connection = new NpgsqlConnection(_adminConnectionString))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {_databaseName}", connection);
            await create.ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = _databaseName };
        ConnectionString = builder.ConnectionString;

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Testing");
            webHost.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Database:Provider"] = "PostgreSql",
                    ["Database:MigrateOnStartup"] = "false",
                    ["ConnectionStrings:Default"] = ConnectionString,
                    ["Jwt:SigningKey"] = "integration-test-signing-key-that-is-long-enough",
                    ["Jwt:AccessTokenMinutes"] = "15",
                    ["Payment:SandboxSecret"] = SandboxSecret,
                    ["Seed:Enabled"] = "false",
                    // The suite registers a user per test from one IP; the production limit
                    // would throttle the suite itself. The limiter has its own test.
                    ["RateLimit:AuthPermitPerMinute"] = "1000",
                }));
        });

        using var scope = Factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await dbContext.Database.MigrateAsync();

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        dbContext.Users.Add(User.Create(AdminEmail, hasher.Hash(AdminPassword), "Integration Admin", UserRole.Admin));

        var category = Category.Create("Integration", "integration", "Category created by the integration fixture");
        dbContext.Categories.Add(category);
        for (int index = 1; index <= 3; index++)
        {
            dbContext.Products.Add(Product.Create(
                $"Integration Product {index}",
                $"integration-product-{index}",
                "A product created by the integration test fixture.",
                100m * index,
                stockQuantity: 1000,
                categoryId: category.Id));
        }

        // A dedicated one-unit product for the concurrency test, so that test never has to
        // touch stock through the admin API and cannot starve the other tests.
        dbContext.Products.Add(Product.Create(
            "Integration Race Product",
            "integration-race-product",
            "A product that exists with exactly one unit for the race test.",
            500m,
            stockQuantity: 1,
            categoryId: category.Id));

        await dbContext.SaveChangesAsync();
        Available = true;
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        if (string.IsNullOrWhiteSpace(_adminConnectionString) || string.IsNullOrEmpty(_databaseName))
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_databaseName} WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }
}
