using System.ComponentModel.DataAnnotations;

namespace FreshCart.Api.Contracts;

public sealed record CartItemResponse(
    Guid ProductId,
    string Name,
    string Slug,
    string? ImageUrl,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal,
    int AvailableStock,
    bool IsAvailable);

public sealed record CartResponse(
    IReadOnlyList<CartItemResponse> Items,
    int ItemCount,
    decimal Subtotal,
    string Currency);

public sealed record AddCartItemRequest(
    [property: Required] Guid ProductId,
    [property: Range(1, 1000)] int Quantity);

public sealed record UpdateCartItemRequest([property: Range(0, 1000)] int Quantity);
