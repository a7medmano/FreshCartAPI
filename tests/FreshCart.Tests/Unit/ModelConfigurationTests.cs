using FreshCart.Domain;
using FreshCart.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace FreshCart.Tests.Unit;

/// <summary>
/// The model has to be valid on both providers. These tests build the model without opening a
/// connection, which is enough to catch provider-specific SQL written by hand.
/// </summary>
public sealed class ModelConfigurationTests
{
    private const string IndexName = "ux_orders_user_id_idempotency_key";

    [Fact]
    [Trait("Category", "Unit")]
    public void The_idempotency_index_uses_the_sql_server_column_name()
    {
        using var context = Build("Server=127.0.0.1,1433;Database=Model;User Id=sa;Password=NotUsed1!;TrustServerCertificate=True", postgres: false);

        string? filter = IdempotencyIndexFilter(context);

        Assert.Equal("[IdempotencyKey] IS NOT NULL", filter);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void The_idempotency_index_quotes_the_postgresql_column_name()
    {
        using var context = Build("Host=127.0.0.1;Database=model;Username=u;Password=NotUsed1!", postgres: true);

        string? filter = IdempotencyIndexFilter(context);

        // PostgreSQL folds unquoted identifiers to lower case, so the column must be quoted:
        // a bare `idempotency_key` would fail at migration time (this test caught that bug).
        Assert.Equal("\"IdempotencyKey\" IS NOT NULL", filter);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Ids_are_never_generated_by_the_database()
    {
        using var context = Build("Server=127.0.0.1,1433;Database=Model;User Id=sa;Password=NotUsed1!;TrustServerCertificate=True", postgres: false);

        var product = context.Model.FindEntityType(typeof(Product));

        Assert.NotNull(product);
        Assert.Equal(ValueGenerated.Never, product!.FindProperty(nameof(Product.Id))!.ValueGenerated);
    }

    private static AppDbContext Build(string connectionString, bool postgres)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        if (postgres)
        {
            builder.UseNpgsql(connectionString);
        }
        else
        {
            builder.UseSqlServer(connectionString);
        }

        return new AppDbContext(builder.Options);
    }

    private static string? IdempotencyIndexFilter(AppDbContext context) => context.Model
        .FindEntityType(typeof(Order))!
        .GetIndexes()
        .Single(index => index.GetDatabaseName() == IndexName)
        .GetFilter();
}
