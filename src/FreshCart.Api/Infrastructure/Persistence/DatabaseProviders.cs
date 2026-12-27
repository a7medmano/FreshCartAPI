using Microsoft.EntityFrameworkCore;

namespace FreshCart.Api.Infrastructure.Persistence;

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

        return IsPostgreSql(provider)
            ? options.UseNpgsql(connectionString)
            : options.UseSqlServer(connectionString);
    }
}
