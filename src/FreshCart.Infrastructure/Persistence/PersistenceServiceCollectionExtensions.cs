using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FreshCart.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        string? configuredProvider = configuration["Database:Provider"];
        if (configuredProvider is not null
            && !DatabaseProviders.All.Contains(configuredProvider, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Unknown database provider '{configuredProvider}'. Use one of: {string.Join(", ", DatabaseProviders.All)}.");
        }

        // TimeProvider is the clock the context stamps CreatedAt/UpdatedAt with; tests can
        // replace it with a fake, which is why it is not DateTimeOffset.UtcNow in the entities.
        services.TryAddSingleton(TimeProvider.System);

        services.TryAddSingleton<Security.IPasswordHasher, Security.AspNetPasswordHasher>();
        services.AddScoped<DatabaseSeeder>();

        // Configuration is read when the context is built, not when it is registered, so a
        // test host or a late configuration source is still respected.
        services.AddDbContext<AppDbContext>((serviceProvider, options) =>
        {
            var configuration = serviceProvider.GetRequiredService<IConfiguration>();
            string provider = configuration["Database:Provider"] ?? DatabaseProviders.SqlServer;
            string connectionString = configuration.GetConnectionString("Default") ?? string.Empty;

            options.UseConfiguredProvider(provider, connectionString);
        });

        return services;
    }
}
