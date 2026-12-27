using FreshCart.Domain;
using Xunit;

namespace FreshCart.Tests.Unit.DomainRules;

public sealed class OrderTests
{
    private static Order NewOrder(params OrderItem[] items) => Order.Create(
        userId: Guid.CreateVersion7(),
        orderNumber: "FC-2026-000001",
        items: items,
        currency: "EGP",
        fullName: "Ahmed Sobhi",
        phone: "+201113098718",
        street: "12 El Nasr Street",
        city: "Cairo",
        governorate: "Cairo",
        postalCode: null,
        notes: null,
        idempotencyKey: null);

    [Fact]
    [Trait("Category", "Unit")]
    public void Create_snapshots_prices_and_computes_totals()
    {
        var order = NewOrder(OrderItem.Snapshot(Guid.CreateVersion7(), "Laptop", 1000m, 2));

        Assert.Equal(2000m, order.Subtotal);
        Assert.Equal(50m, order.ShippingCost);
        Assert.Equal(2050m, order.Total);
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Single(order.History);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Shipping_is_free_above_the_threshold()
    {
        var order = NewOrder(OrderItem.Snapshot(Guid.CreateVersion7(), "Laptop", 5000m, 1));

        Assert.Equal(0m, order.ShippingCost);
        Assert.Equal(5000m, order.Total);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void An_order_needs_at_least_one_line()
    {
        Assert.Throws<DomainValidationException>(() => NewOrder());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void MarkPaid_moves_pending_to_paid_and_records_history()
    {
        var order = NewOrder(OrderItem.Snapshot(Guid.CreateVersion7(), "Laptop", 100m, 1));

        order.MarkPaid(DateTimeOffset.UtcNow);

        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(PaymentStatus.Succeeded, order.PaymentStatus);
        Assert.NotNull(order.PaidAt);
        Assert.Equal(2, order.History.Count);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void A_shipped_order_cannot_be_cancelled()
    {
        var order = NewOrder(OrderItem.Snapshot(Guid.CreateVersion7(), "Laptop", 100m, 1));
        var now = DateTimeOffset.UtcNow;
        order.MarkPaid(now);
        order.TransitionTo(OrderStatus.Processing, null, null, now);
        order.TransitionTo(OrderStatus.Shipped, null, null, now);

        Assert.Throws<InvalidStatusTransitionException>(() => order.Cancel(now, null, "changed my mind"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Cancelling_a_paid_order_refunds_it()
    {
        var order = NewOrder(OrderItem.Snapshot(Guid.CreateVersion7(), "Laptop", 100m, 1));
        var now = DateTimeOffset.UtcNow;
        order.MarkPaid(now);

        order.Cancel(now, null, "out of stock");

        // The contract's state machine has no Paid to Cancelled edge: money moved, so it is a refund.
        Assert.Equal(OrderStatus.Refunded, order.Status);
        Assert.Equal(PaymentStatus.Refunded, order.PaymentStatus);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Cancelling_an_unpaid_order_cancels_it()
    {
        var order = NewOrder(OrderItem.Snapshot(Guid.CreateVersion7(), "Laptop", 100m, 1));

        order.Cancel(DateTimeOffset.UtcNow, null, "changed my mind");

        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Equal(PaymentStatus.Pending, order.PaymentStatus);
        Assert.NotNull(order.CancelledAt);
    }
}
