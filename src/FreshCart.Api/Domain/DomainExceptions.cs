namespace FreshCart.Api.Domain;

/// <summary>
/// A rule was broken. The API maps these to 409 problem-details with a stable code
/// (see docs/api-contract.md section 3); they are never a 500.
/// </summary>
public abstract class DomainException(string message) : Exception(message);

public sealed class InsufficientStockException(Guid productId, int available, int requested)
    : DomainException($"Product {productId} has {available} in stock, {requested} requested.")
{
    public Guid ProductId { get; } = productId;
    public int Available { get; } = available;
    public int Requested { get; } = requested;
}

public sealed class InvalidStatusTransitionException(OrderStatus from, OrderStatus to)
    : DomainException($"Order status cannot change from {from} to {to}.")
{
    public OrderStatus From { get; } = from;
    public OrderStatus To { get; } = to;
}

public sealed class DomainValidationException(string message) : DomainException(message);
