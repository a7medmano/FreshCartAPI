using System.ComponentModel.DataAnnotations;

namespace FreshCart.Api.Contracts;

public sealed record CategoryRef(Guid Id, string Name, string Slug);

public sealed record CategoryResponse(Guid Id, string Name, string Slug, string? Description, int ProductCount);

public sealed record CreateCategoryRequest(
    [property: Required, MinLength(2), MaxLength(120)] string Name,
    [property: MaxLength(500)] string? Description);

public sealed record UpdateCategoryRequest(
    [property: Required, MinLength(2), MaxLength(120)] string Name,
    [property: MaxLength(500)] string? Description);

public sealed record ProductSummaryResponse(
    Guid Id,
    string Name,
    string Slug,
    decimal Price,
    string Currency,
    int StockQuantity,
    bool InStock,
    string? ImageUrl,
    CategoryRef Category);

public sealed record ProductDetailResponse(
    Guid Id,
    string Name,
    string Slug,
    string Description,
    decimal Price,
    string Currency,
    int StockQuantity,
    bool InStock,
    string? ImageUrl,
    bool IsActive,
    CategoryRef Category,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreateProductRequest(
    [property: Required, MinLength(2), MaxLength(200)] string Name,
    [property: Required, MinLength(10), MaxLength(2000)] string Description,
    [property: Range(0.01, 9_999_999.99)] decimal Price,
    [property: Range(0, int.MaxValue)] int StockQuantity,
    [property: Required] Guid CategoryId,
    [property: Url, MaxLength(500)] string? ImageUrl);

public sealed record UpdateProductRequest(
    [property: Required, MinLength(2), MaxLength(200)] string Name,
    [property: Required, MinLength(10), MaxLength(2000)] string Description,
    [property: Range(0.01, 9_999_999.99)] decimal Price,
    [property: Required] Guid CategoryId,
    [property: Url, MaxLength(500)] string? ImageUrl);

public sealed record AdjustStockRequest([property: Range(-10_000, 10_000)] int Delta);

public sealed record StockResponse(Guid Id, int StockQuantity, DateTimeOffset UpdatedAt);

public sealed record PageResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalItems, int TotalPages);
