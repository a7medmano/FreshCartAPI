using FreshCart.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FreshCart.Api.Infrastructure.Persistence.Configurations;

public sealed class CartConfiguration : IEntityTypeConfiguration<Cart>
{
    public void Configure(EntityTypeBuilder<Cart> builder)
    {
        builder.ToTable("carts");
        builder.HasKey(cart => cart.Id);
        builder.HasIndex(cart => cart.UserId).IsUnique().HasDatabaseName("ux_carts_user_id");
        builder.HasOne<User>().WithMany().HasForeignKey(cart => cart.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(cart => cart.Items).WithOne().HasForeignKey(item => item.CartId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(cart => cart.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class CartItemConfiguration : IEntityTypeConfiguration<CartItem>
{
    public void Configure(EntityTypeBuilder<CartItem> builder)
    {
        builder.ToTable("cart_items");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Quantity).IsRequired();
        builder.HasIndex(item => new { item.CartId, item.ProductId })
            .IsUnique()
            .HasDatabaseName("ux_cart_items_cart_id_product_id");
        builder.HasIndex(item => item.ProductId).HasDatabaseName("ix_cart_items_product_id");
        builder.HasOne<Product>().WithMany().HasForeignKey(item => item.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
