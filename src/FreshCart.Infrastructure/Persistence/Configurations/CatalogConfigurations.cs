using FreshCart.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FreshCart.Infrastructure.Persistence.Configurations;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");
        builder.HasKey(category => category.Id);
        builder.Property(category => category.Name).HasMaxLength(120).IsRequired();
        builder.Property(category => category.Slug).HasMaxLength(140).IsRequired();
        builder.Property(category => category.Description).HasMaxLength(500);
        builder.HasIndex(category => category.Slug).IsUnique().HasDatabaseName("ux_categories_slug");
    }
}

public sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products");
        builder.HasKey(product => product.Id);
        builder.Property(product => product.Name).HasMaxLength(200).IsRequired();
        builder.Property(product => product.Slug).HasMaxLength(220).IsRequired();
        builder.Property(product => product.Description).HasMaxLength(2000).IsRequired();
        builder.Property(product => product.Price).HasPrecision(18, 2);
        builder.Property(product => product.Currency).HasMaxLength(3).IsRequired();
        builder.Property(product => product.ImageUrl).HasMaxLength(500);
        builder.Property(product => product.IsActive).IsRequired();

        // Optimistic concurrency without a provider-specific type (docs/architecture.md D7).
        builder.Property(product => product.Version).IsConcurrencyToken();

        builder.HasIndex(product => product.Slug).IsUnique().HasDatabaseName("ux_products_slug");
        builder.HasIndex(product => new { product.CategoryId, product.IsActive })
            .HasDatabaseName("ix_products_category_id_is_active");
        builder.HasIndex(product => new { product.IsActive, product.Price })
            .HasDatabaseName("ix_products_is_active_price");
        builder.HasOne(product => product.Category).WithMany(category => category.Products)
            .HasForeignKey(product => product.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        // Soft delete: inactive products disappear from every query unless a caller opts in
        // with IgnoreQueryFilters() (admin screens).
        builder.HasQueryFilter(product => product.IsActive);
    }
}
