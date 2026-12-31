using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FreshCart.Infrastructure.Persistence;

/// <summary>
/// Used by <c>dotnet ef</c> only. The provider is chosen the same way the application chooses
/// it, so a migration is always generated for a named provider:
/// <code>
/// dotnet ef migrations add Initial --project src/FreshCart.Api -- --provider SqlServer
/// dotnet ef migrations add Initial --project src/FreshCart.Api -- --provider PostgreSql
/// </code>
/// A connection string is required (environment variable <c>CONNECTIONSTRINGS__DEFAULT</c>);
/// no credential is ever compiled into the assembly.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        string provider = ReadArgument(args, "--provider")
            ?? Environment.GetEnvironmentVariable("DATABASE__PROVIDER")
            ?? DatabaseProviders.SqlServer;

        string connectionString = ReadArgument(args, "--connection")
            ?? Environment.GetEnvironmentVariable("CONNECTIONSTRINGS__DEFAULT")
            ?? string.Empty;

        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseConfiguredProvider(provider, connectionString);

        return new AppDbContext(optionsBuilder.Options);
    }

    private static string? ReadArgument(string[] args, string name)
    {
        for (int index = 0; index < args.Length - 1; index++)
        {
            if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }

        return null;
    }
}
