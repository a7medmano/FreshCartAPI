using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FreshCart.Api.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration["Database:Provider"] ?? DatabaseProviders.SqlServer;
        var connectionString = configuration.GetConnectionString("Default") ?? string.Empty;

        // TimeProvider is the clock the context stamps CreatedAt/UpdatedAt with; tests can
        // replace it with a fake, which is why it is not DateTimeOffset.UtcNow in the entities.
        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<AppDbContext>(options =>
        {
            options.UseConfiguredProvider(provider, connectionString);
        });

        return services;
    }
}
