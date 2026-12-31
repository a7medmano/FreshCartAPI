namespace FreshCart.Domain;

public static class ShippingPolicy
{
    public const decimal FlatRate = 50m;
    public const decimal FreeShippingThreshold = 5000m;

    public static decimal Calculate(decimal subtotal) => subtotal >= FreeShippingThreshold ? 0m : FlatRate;
}

public sealed class Order : AuditableEntity
{
    private readonly List<OrderItem> _items = [];
    private readonly List<OrderStatusHistory> _history = [];

    private Order()
    {
    }

    public string OrderNumber { get; private set; } = null!;

    public Guid UserId { get; private set; }

    public OrderStatus Status { get; private set; } = OrderStatus.Pending;

    public PaymentStatus PaymentStatus { get; private set; } = PaymentStatus.Pending;

    public decimal Subtotal { get; private set; }

    public decimal ShippingCost { get; private set; }

    public decimal Total { get; private set; }

    public string Currency { get; private set; } = "EGP";

    public string ShippingFullName { get; private set; } = null!;

    public string ShippingPhone { get; private set; } = null!;

    public string ShippingStreet { get; private set; } = null!;

    public string ShippingCity { get; private set; } = null!;

    public string ShippingGovernorate { get; private set; } = null!;

    public string? ShippingPostalCode { get; private set; }

    public string? Notes { get; private set; }

    public string? IdempotencyKey { get; private set; }

    public DateTimeOffset? PaidAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public int Version { get; private set; }

    public IReadOnlyCollection<OrderItem> Items => _items;

    public IReadOnlyCollection<OrderStatusHistory> History => _history;

    public static Order Create(
        Guid userId,
        string orderNumber,
        IEnumerable<OrderItem> items,
        string currency,
        string fullName,
        string phone,
        string street,
        string city,
        string governorate,
        string? postalCode,
        string? notes,
        string? idempotencyKey)
    {
        var lines = items.ToList();
        if (lines.Count == 0)
        {
            throw new DomainValidationException("An order needs at least one line.");
        }

        decimal subtotal = lines.Sum(line => line.LineTotal);
        decimal shipping = ShippingPolicy.Calculate(subtotal);

        var order = new Order
        {
            UserId = userId,
            OrderNumber = orderNumber,
            Subtotal = subtotal,
            ShippingCost = shipping,
            Total = subtotal + shipping,
            Currency = currency,
            ShippingFullName = fullName,
            ShippingPhone = phone,
            ShippingStreet = street,
            ShippingCity = city,
            ShippingGovernorate = governorate,
            ShippingPostalCode = postalCode,
            Notes = notes,
            IdempotencyKey = idempotencyKey,
        };

        order._items.AddRange(lines);
        order._history.Add(OrderStatusHistory.Record(order.Id, null, OrderStatus.Pending, null, "Order created"));
        return order;
    }

    /// <summary>Payment settled: only a Pending order can become Paid.</summary>
    public void MarkPaid(DateTimeOffset now)
    {
        TransitionTo(OrderStatus.Paid, null, "Payment succeeded", now);
        PaymentStatus = PaymentStatus.Succeeded;
        PaidAt = now;
    }

    /// <summary>
    /// Cancels before shipping. An unpaid order becomes Cancelled; a paid one becomes Refunded,
    /// because the state machine in docs/api-contract.md section 9.4 has no Paid to Cancelled edge.
    /// </summary>
    public void Cancel(DateTimeOffset now, Guid? changedByUserId, string? reason)
    {
        bool paid = PaymentStatus == PaymentStatus.Succeeded;
        TransitionTo(paid ? OrderStatus.Refunded : OrderStatus.Cancelled, changedByUserId, reason, now);

        if (paid)
        {
            PaymentStatus = PaymentStatus.Refunded;
        }
        else
        {
            CancelledAt = now;
        }
    }

    /// <summary>
    /// The only place an order status changes. Anything the state machine does not allow is a
    /// domain error, which the API surfaces as 409 invalid-status-transition.
    /// </summary>
    public void TransitionTo(OrderStatus next, Guid? changedByUserId, string? reason, DateTimeOffset now)
    {
        if (!OrderStatusMachine.IsAllowed(Status, next))
        {
            throw new InvalidStatusTransitionException(Status, next);
        }

        _history.Add(OrderStatusHistory.Record(Id, Status, next, changedByUserId, reason));
        Status = next;
        Version++;
        UpdatedAt = now;
    }
}

public static class OrderStatusMachine
{
    private static readonly Dictionary<OrderStatus, OrderStatus[]> Allowed = new()
    {
        [OrderStatus.Pending] = [OrderStatus.Paid, OrderStatus.Cancelled],
        [OrderStatus.Paid] = [OrderStatus.Processing, OrderStatus.Refunded],
        [OrderStatus.Processing] = [OrderStatus.Shipped, OrderStatus.Refunded],
        [OrderStatus.Shipped] = [OrderStatus.Delivered],
        [OrderStatus.Delivered] = [],
        [OrderStatus.Cancelled] = [],
        [OrderStatus.Refunded] = [],
    };

    public static bool IsAllowed(OrderStatus from, OrderStatus to) =>
        Allowed.TryGetValue(from, out var targets) && targets.Contains(to);
}

public sealed class OrderItem : AuditableEntity
{
    private OrderItem()
    {
    }

    public Guid OrderId { get; private set; }

    public Guid ProductId { get; private set; }

    public string ProductName { get; private set; } = null!;

    public decimal UnitPrice { get; private set; }

    public int Quantity { get; private set; }

    public decimal LineTotal { get; private set; }

    /// <summary>Snapshot line: the price at checkout, not the product's price today.</summary>
    public static OrderItem Snapshot(Guid productId, string productName, decimal unitPrice, int quantity)
    {
        if (quantity <= 0)
        {
            throw new DomainValidationException("Quantity must be greater than zero.");
        }

        return new OrderItem
        {
            ProductId = productId,
            ProductName = productName,
            UnitPrice = unitPrice,
            Quantity = quantity,
            LineTotal = unitPrice * quantity,
        };
    }
}

public sealed class OrderStatusHistory : AuditableEntity
{
    private OrderStatusHistory()
    {
    }

    public Guid OrderId { get; private set; }

    public OrderStatus? FromStatus { get; private set; }

    public OrderStatus ToStatus { get; private set; }

    public Guid? ChangedByUserId { get; private set; }

    public string? Reason { get; private set; }

    public static OrderStatusHistory Record(
        Guid orderId,
        OrderStatus? from,
        OrderStatus to,
        Guid? changedByUserId,
        string? reason) =>
        new()
        {
            OrderId = orderId,
            FromStatus = from,
            ToStatus = to,
            ChangedByUserId = changedByUserId,
            Reason = reason,
        };
}
