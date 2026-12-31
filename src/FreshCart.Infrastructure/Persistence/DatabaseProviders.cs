using Microsoft.EntityFrameworkCore;

namespace FreshCart.Infrastructure.Persistence;

/// <summary>
/// One model, two providers (docs/architecture.md section 8). SQL Server is the development
/// database because that is what the local market asks for; PostgreSQL backs the free hosted
/// demo. Nothing outside this file and the migration folders knows which one is live.
/// </summary>
public static class DatabaseProviders
{
    public const string SqlServer = "SqlServer";
    public const string PostgreSql = "PostgreSql";

    public static readonly string[] All = [SqlServer, PostgreSql];

    /// <summary>
    /// Each provider keeps its own migration set in its own assembly: EF Core allows only one
    /// migration set per DbContext per assembly, so two providers cannot share one.
    /// </summary>
    public static string MigrationsAssemblyFor(string provider) => IsPostgreSql(provider)
        ? "FreshCart.Migrations.PostgreSql"
        : "FreshCart.Migrations.SqlServer";

    public static bool IsPostgreSql(string provider) =>
        string.Equals(provider, PostgreSql, StringComparison.OrdinalIgnoreCase);

    /// <summary>Applies the configured provider to the options builder.</summary>
    public static DbContextOptionsBuilder UseConfiguredProvider(
        this DbContextOptionsBuilder options,
        string provider,
        string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "No database connection string was configured. Set ConnectionStrings__Default " +
                "(or ConnectionStrings:Default in appsettings) - see .env.example.");
        }

        string migrationsAssembly = MigrationsAssemblyFor(provider);

        return IsPostgreSql(provider)
            ? options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(migrationsAssembly))
            : options.UseSqlServer(connectionString, sqlServer => sqlServer.MigrationsAssembly(migrationsAssembly));
    }
}
