using Microsoft.EntityFrameworkCore;

namespace FreshCart.Api.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration["Database:Provider"] ?? DatabaseProviders.SqlServer;
        var connectionString = configuration.GetConnectionString("Default") ?? string.Empty;

        services.AddDbContext<AppDbContext>(options =>
        {
            options.UseConfiguredProvider(provider, connectionString);
        });

        return services;
    }
}
