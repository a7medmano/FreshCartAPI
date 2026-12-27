using System.ComponentModel.DataAnnotations;
using FreshCart.Domain;

namespace FreshCart.Api.Contracts;

public sealed record ShippingAddressRequest(
    [property: Required, MinLength(2), MaxLength(200)] string FullName,
    [property: Required, RegularExpression(@"^[+0-9][0-9 \-]{6,29}$")] string Phone,
    [property: Required, MinLength(5), MaxLength(300)] string Street,
    [property: Required, MinLength(2), MaxLength(100)] string City,
    [property: Required, MinLength(2), MaxLength(100)] string Governorate,
    [property: MaxLength(20)] string? PostalCode);

public sealed record CreateOrderRequest(
    [property: Required] ShippingAddressRequest ShippingAddress,
    [property: MaxLength(500)] string? Notes,
    [property: Required] string PaymentMethod = "Sandbox");

public sealed record ShippingAddressResponse(
    string FullName,
    string Phone,
    string Street,
    string City,
    string Governorate,
    string? PostalCode);

public sealed record OrderItemResponse(
    Guid ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);

public sealed record PaymentSummaryResponse(
    Guid PaymentId,
    string Status,
    decimal Amount,
    string Currency,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SettledAt,
    string? FailureReason);

public sealed record OrderResponse(
    Guid Id,
    string OrderNumber,
    string Status,
    string PaymentStatus,
    IReadOnlyList<OrderItemResponse> Items,
    decimal Subtotal,
    decimal ShippingCost,
    decimal Total,
    string Currency,
    ShippingAddressResponse ShippingAddress,
    string? Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PaidAt,
    DateTimeOffset? CancelledAt,
    PaymentSummaryResponse? LatestPayment);

public sealed record OrderSummaryResponse(
    Guid Id,
    string OrderNumber,
    string Status,
    string PaymentStatus,
    decimal Total,
    string Currency,
    int ItemCount,
    DateTimeOffset CreatedAt);

public sealed record UpdateOrderStatusRequest(
    [property: Required] OrderStatus Status,
    [property: MaxLength(200)] string? Reason);
