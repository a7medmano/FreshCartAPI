using FreshCart.Api.Common;
using FreshCart.Api.Contracts;
using FreshCart.Domain;
using FreshCart.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FreshCart.Api.Application;

/// <summary>The caller's cart. A cart belongs to a user, so no endpoint takes a cart id.</summary>
public sealed class CartService(AppDbContext dbContext)
{
    public async Task<CartResponse> GetCartAsync(Guid userId, CancellationToken ct)
    {
        var cart = await LoadCartAsync(userId, tracking: false, ct);
        return cart is null
            ? new CartResponse([], 0, 0m, "EGP")
            : await ToResponseAsync(cart, ct);
    }

    public async Task<(CartResponse? Result, string? Error)> AddItemAsync(Guid userId, AddCartItemRequest request, CancellationToken ct)
    {
        var product = await dbContext.Products.SingleOrDefaultAsync(candidate => candidate.Id == request.ProductId, ct);
        if (product is null)
        {
            return (null, ProblemCodes.NotFound);
        }

        var cart = await LoadCartAsync(userId, tracking: true, ct) ?? Cart.CreateFor(userId);
        if (dbContext.Entry(cart).State == EntityState.Detached)
        {
            dbContext.Carts.Add(cart);
        }

        try
        {
            cart.AddOrIncrement(product.Id, request.Quantity, product.StockQuantity);
        }
        catch (InsufficientStockException)
        {
            return (null, ProblemCodes.InsufficientStock);
        }

        await dbContext.SaveChangesAsync(ct);
        return (await ToResponseAsync(cart, ct), null);
    }

    public async Task<(CartResponse? Result, string? Error)> SetQuantityAsync(
        Guid userId, Guid productId, int quantity, CancellationToken ct)
    {
        var cart = await LoadCartAsync(userId, tracking: true, ct);
        if (cart is null || cart.Items.All(item => item.ProductId != productId))
        {
            return (null, ProblemCodes.NotFound);
        }

        var product = await dbContext.Products.SingleOrDefaultAsync(candidate => candidate.Id == productId, ct);
        if (product is null)
        {
            return (null, ProblemCodes.ProductUnavailable);
        }

        try
        {
            cart.SetQuantity(productId, quantity, product.StockQuantity);
        }
        catch (InsufficientStockException)
        {
            return (null, ProblemCodes.InsufficientStock);
        }
        catch (DomainValidationException)
        {
            return (null, ProblemCodes.NotFound);
        }

        await dbContext.SaveChangesAsync(ct);
        return (await ToResponseAsync(cart, ct), null);
    }

    public async Task<(CartResponse? Result, string? Error)> RemoveItemAsync(Guid userId, Guid productId, CancellationToken ct)
    {
        var cart = await LoadCartAsync(userId, tracking: true, ct);
        if (cart is null)
        {
            return (null, ProblemCodes.NotFound);
        }

        try
        {
            cart.Remove(productId);
        }
        catch (DomainValidationException)
        {
            return (null, ProblemCodes.NotFound);
        }

        await dbContext.SaveChangesAsync(ct);
        return (await ToResponseAsync(cart, ct), null);
    }

    public async Task ClearAsync(Guid userId, CancellationToken ct)
    {
        var cart = await LoadCartAsync(userId, tracking: true, ct);
        if (cart is null)
        {
            return;
        }

        cart.Clear();
        await dbContext.SaveChangesAsync(ct);
    }

    internal Task<Cart?> LoadCartAsync(Guid userId, bool tracking, CancellationToken ct)
    {
        var query = tracking ? dbContext.Carts : dbContext.Carts.AsNoTracking();
        return query.Include(cart => cart.Items).SingleOrDefaultAsync(cart => cart.UserId == userId, ct);
    }

    private async Task<CartResponse> ToResponseAsync(Cart cart, CancellationToken ct)
    {
        var productIds = cart.Items.Select(item => item.ProductId).ToList();
        var products = await dbContext.Products
            .IgnoreQueryFilters()
            .Where(product => productIds.Contains(product.Id))
            .Select(product => new { product.Id, product.Name, product.Slug, product.ImageUrl, product.Price, product.StockQuantity, product.IsActive, product.Currency })
            .ToDictionaryAsync(product => product.Id, ct);

        var items = new List<CartItemResponse>();
        foreach (var item in cart.Items.OrderBy(line => line.CreatedAt))
        {
            if (!products.TryGetValue(item.ProductId, out var product))
            {
                continue;
            }

            items.Add(new CartItemResponse(
                product.Id,
                product.Name,
                product.Slug,
                product.ImageUrl,
                product.Price,
                item.Quantity,
                product.Price * item.Quantity,
                product.StockQuantity,
                product.IsActive && product.StockQuantity >= item.Quantity));
        }

        decimal subtotal = items.Sum(item => item.LineTotal);
        string currency = products.Values.FirstOrDefault()?.Currency ?? "EGP";
        return new CartResponse(items, items.Sum(item => item.Quantity), subtotal, currency);
    }
}
