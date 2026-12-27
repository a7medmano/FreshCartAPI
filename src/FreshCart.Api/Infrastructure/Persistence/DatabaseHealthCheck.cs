using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FreshCart.Api.Infrastructure.Persistence;

/// <summary>
/// Readiness probe: the API is ready only when the database answers. Liveness deliberately
/// does not run this check (docs/api-contract.md section 11).
/// </summary>
public sealed class DatabaseHealthCheck(AppDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var reachable = await dbContext.Database.CanConnectAsync(cancellationToken);
            return reachable
                ? HealthCheckResult.Healthy("Database reachable.")
                : HealthCheckResult.Unhealthy("Database did not answer.");
        }
        catch (Exception exception)
        {
            // The message stays generic: a connection string must never reach a response body.
            return HealthCheckResult.Unhealthy("Database did not answer.", exception);
        }
    }
}
