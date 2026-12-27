using FreshCart.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FreshCart.Api.Infrastructure.Persistence.Configurations;

public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(order => order.Id);
        builder.Property(order => order.OrderNumber).HasMaxLength(20).IsRequired();
        builder.Property(order => order.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(order => order.PaymentStatus).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(order => order.Subtotal).HasPrecision(18, 2);
        builder.Property(order => order.ShippingCost).HasPrecision(18, 2);
        builder.Property(order => order.Total).HasPrecision(18, 2);
        builder.Property(order => order.Currency).HasMaxLength(3).IsRequired();
        builder.Property(order => order.ShippingFullName).HasMaxLength(200).IsRequired();
        builder.Property(order => order.ShippingPhone).HasMaxLength(30).IsRequired();
        builder.Property(order => order.ShippingStreet).HasMaxLength(300).IsRequired();
        builder.Property(order => order.ShippingCity).HasMaxLength(100).IsRequired();
        builder.Property(order => order.ShippingGovernorate).HasMaxLength(100).IsRequired();
        builder.Property(order => order.ShippingPostalCode).HasMaxLength(20);
        builder.Property(order => order.Notes).HasMaxLength(500);
        builder.Property(order => order.IdempotencyKey).HasMaxLength(64);
        builder.Property(order => order.Version).IsConcurrencyToken();

        builder.HasIndex(order => order.OrderNumber).IsUnique().HasDatabaseName("ux_orders_order_number");
        builder.HasIndex(order => new { order.UserId, order.CreatedAt }).HasDatabaseName("ix_orders_user_id_created_at");
        builder.HasIndex(order => new { order.UserId, order.IdempotencyKey })
            .IsUnique()
            .HasFilter("idempotency_key IS NOT NULL")
            .HasDatabaseName("ux_orders_user_id_idempotency_key");

        builder.HasOne<User>().WithMany().HasForeignKey(order => order.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(order => order.Items).WithOne().HasForeignKey(item => item.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(order => order.History).WithOne().HasForeignKey(history => history.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(order => order.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(order => order.History).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> builder)
    {
        builder.ToTable("order_items");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.ProductName).HasMaxLength(200).IsRequired();
        builder.Property(item => item.UnitPrice).HasPrecision(18, 2);
        builder.Property(item => item.LineTotal).HasPrecision(18, 2);
        builder.HasIndex(item => item.OrderId).HasDatabaseName("ix_order_items_order_id");
        builder.HasIndex(item => item.ProductId).HasDatabaseName("ix_order_items_product_id");
        builder.HasOne<Product>().WithMany().HasForeignKey(item => item.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class OrderStatusHistoryConfiguration : IEntityTypeConfiguration<OrderStatusHistory>
{
    public void Configure(EntityTypeBuilder<OrderStatusHistory> builder)
    {
        builder.ToTable("order_status_history");
        builder.HasKey(history => history.Id);
        builder.Property(history => history.FromStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(history => history.ToStatus).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(history => history.Reason).HasMaxLength(200);
        builder.HasIndex(history => new { history.OrderId, history.CreatedAt })
            .HasDatabaseName("ix_order_status_history_order_id_created_at");
        builder.HasOne<User>().WithMany().HasForeignKey(history => history.ChangedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments");
        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.Provider).HasMaxLength(30).IsRequired();
        builder.Property(payment => payment.ProviderReference).HasMaxLength(64).IsRequired();
        builder.Property(payment => payment.Amount).HasPrecision(18, 2);
        builder.Property(payment => payment.Currency).HasMaxLength(3).IsRequired();
        builder.Property(payment => payment.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(payment => payment.FailureReason).HasMaxLength(200);
        builder.HasIndex(payment => payment.ProviderReference).IsUnique()
            .HasDatabaseName("ux_payments_provider_reference");
        builder.HasIndex(payment => payment.OrderId).HasDatabaseName("ix_payments_order_id");
        builder.HasOne<Order>().WithMany().HasForeignKey(payment => payment.OrderId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
