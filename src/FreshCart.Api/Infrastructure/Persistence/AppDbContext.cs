using Microsoft.EntityFrameworkCore;

namespace FreshCart.Api.Infrastructure.Persistence;

/// <summary>
/// The single persistence context. Entity sets and their configurations land in Phase 2 with
/// the domain model described in docs/architecture.md section 9; the context exists now so
/// that configuration, health checks, design-time tooling and tests are wired end to end.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Entity configurations live in Infrastructure/Persistence/Configurations and are
        // picked up by convention, so the model never grows inside this method.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
