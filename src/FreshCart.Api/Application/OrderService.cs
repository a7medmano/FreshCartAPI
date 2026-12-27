using FreshCart.Api.Common;
using FreshCart.Api.Contracts;
using FreshCart.Domain;
using FreshCart.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FreshCart.Api.Application;

public sealed class OrderService(AppDbContext dbContext, CartService cartService, TimeProvider timeProvider)
{
    /// <summary>
    /// Turns the cart into an order in one transaction: re-check stock, snapshot prices and
    /// names, decrement stock with a concurrency check, write the order and its history, clear
    /// the cart. A replay with the same idempotency key returns the first order.
    /// </summary>
    public async Task<(OrderResponse? Result, string? Error, bool Replayed)> CheckoutAsync(
        Guid userId,
        CreateOrderRequest request,
        string? idempotencyKey,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existing = await dbContext.Orders
                .Include(order => order.Items)
                .SingleOrDefaultAsync(order => order.UserId == userId && order.IdempotencyKey == idempotencyKey, ct);

            if (existing is not null)
            {
                return (await ToResponseAsync(existing, ct), null, true);
            }
        }

        var cart = await cartService.LoadCartAsync(userId, tracking: true, ct);
        if (cart is null || cart.Items.Count == 0)
        {
            return (null, ProblemCodes.CartEmpty, false);
        }

        var productIds = cart.Items.Select(item => item.ProductId).ToList();
        var products = await dbContext.Products
            .Where(product => productIds.Contains(product.Id))
            .ToDictionaryAsync(product => product.Id, ct);

        var lines = new List<OrderItem>();
        foreach (var item in cart.Items)
        {
            if (!products.TryGetValue(item.ProductId, out var product) || !product.IsActive)
            {
                return (null, ProblemCodes.ProductUnavailable, false);
            }

            if (product.StockQuantity < item.Quantity)
            {
                return (null, ProblemCodes.InsufficientStock, false);
            }

            lines.Add(OrderItem.Snapshot(product.Id, product.Name, product.Price, item.Quantity));
        }

        var now = timeProvider.GetUtcNow();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        try
        {
            foreach (var item in cart.Items)
            {
                products[item.ProductId].AdjustStock(-item.Quantity);
            }

            var order = Order.Create(
                userId,
                await NextOrderNumberAsync(now, ct),
                lines,
                "EGP",
                request.ShippingAddress.FullName,
                request.ShippingAddress.Phone,
                request.ShippingAddress.Street,
                request.ShippingAddress.City,
                request.ShippingAddress.Governorate,
                request.ShippingAddress.PostalCode,
                request.Notes,
                idempotencyKey);

            dbContext.Orders.Add(order);
            cart.Clear();

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return (await ToResponseAsync(order, ct), null, false);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            return (null, ProblemCodes.ConcurrentUpdate, false);
        }
    }

    public async Task<PageResponse<OrderSummaryResponse>> ListAsync(
        Guid userId, bool all, string? status, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging.Normalise(page, pageSize);

        var query = dbContext.Orders.AsNoTracking();
        if (!all)
        {
            query = query.Where(order => order.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<OrderStatus>(status, ignoreCase: true, out var parsed))
        {
            query = query.Where(order => order.Status == parsed);
        }

        var total = await query.CountAsync(ct);
        var orders = await query
            .OrderByDescending(order => order.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(order => order.Items)
            .ToListAsync(ct);

        var items = orders.Select(order => new OrderSummaryResponse(
            order.Id,
            order.OrderNumber,
            order.Status.ToString(),
            order.PaymentStatus.ToString(),
            order.Total,
            order.Currency,
            order.Items.Sum(item => item.Quantity),
            order.CreatedAt)).ToList();

        return Paging.ToResponse(items, page, pageSize, total);
    }

    public async Task<OrderResponse?> GetAsync(Guid userId, Guid orderId, bool isAdmin, CancellationToken ct)
    {
        var order = await dbContext.Orders
            .Include(candidate => candidate.Items)
            .Include(candidate => candidate.History)
            .SingleOrDefaultAsync(candidate => candidate.Id == orderId, ct);

        // A foreign order is 404, never 403: the API does not leak existence.
        if (order is null || (!isAdmin && order.UserId != userId))
        {
            return null;
        }

        return await ToResponseAsync(order, ct);
    }

    public async Task<(OrderResponse? Result, string? Error)> CancelAsync(
        Guid userId, Guid orderId, bool isAdmin, CancellationToken ct)
    {
        var order = await dbContext.Orders
            .Include(candidate => candidate.Items)
            .Include(candidate => candidate.History)
            .SingleOrDefaultAsync(candidate => candidate.Id == orderId, ct);

        if (order is null || (!isAdmin && order.UserId != userId))
        {
            return (null, ProblemCodes.NotFound);
        }

        var products = await dbContext.Products
            .Where(product => order.Items.Select(item => item.ProductId).Contains(product.Id))
            .ToDictionaryAsync(product => product.Id, ct);

        try
        {
            order.Cancel(timeProvider.GetUtcNow(), userId, "Cancelled by customer");
        }
        catch (InvalidStatusTransitionException)
        {
            return (null, ProblemCodes.InvalidStatusTransition);
        }

        // Cancelling returns stock to the catalogue.
        foreach (var item in order.Items)
        {
            if (products.TryGetValue(item.ProductId, out var product))
            {
                product.AdjustStock(item.Quantity);
            }
        }

        await dbContext.SaveChangesAsync(ct);
        return (await ToResponseAsync(order, ct), null);
    }

    public async Task<(OrderResponse? Result, string? Error)> UpdateStatusAsync(
        Guid orderId, UpdateOrderStatusRequest request, Guid adminId, CancellationToken ct)
    {
        var order = await dbContext.Orders
            .Include(candidate => candidate.Items)
            .Include(candidate => candidate.History)
            .SingleOrDefaultAsync(candidate => candidate.Id == orderId, ct);

        if (order is null)
        {
            return (null, ProblemCodes.NotFound);
        }

        try
        {
            order.TransitionTo(request.Status, adminId, request.Reason, timeProvider.GetUtcNow());
        }
        catch (InvalidStatusTransitionException)
        {
            return (null, ProblemCodes.InvalidStatusTransition);
        }

        await dbContext.SaveChangesAsync(ct);
        return (await ToResponseAsync(order, ct), null);
    }

    private async Task<string> NextOrderNumberAsync(DateTimeOffset now, CancellationToken ct)
    {
        var year = now.UtcDateTime.Year;
        var count = await dbContext.Orders.IgnoreQueryFilters()
            .CountAsync(order => order.CreatedAt.Year == year, ct);

        // Not a database sequence: a collision is possible under heavy concurrency and is
        // caught by the unique index on order_number (documented limitation, docs/architecture.md D10).
        return $"FC-{year}-{count + 1:D6}";
    }

    private async Task<OrderResponse> ToResponseAsync(Order order, CancellationToken ct)
    {
        var payment = await dbContext.Payments
            .AsNoTracking()
            .Where(candidate => candidate.OrderId == order.Id)
            .OrderByDescending(candidate => candidate.CreatedAt)
            .FirstOrDefaultAsync(ct);

        return new OrderResponse(
            order.Id,
            order.OrderNumber,
            order.Status.ToString(),
            order.PaymentStatus.ToString(),
            order.Items.Select(item => new OrderItemResponse(
                item.ProductId, item.ProductName, item.UnitPrice, item.Quantity, item.LineTotal)).ToList(),
            order.Subtotal,
            order.ShippingCost,
            order.Total,
            order.Currency,
            new ShippingAddressResponse(
                order.ShippingFullName,
                order.ShippingPhone,
                order.ShippingStreet,
                order.ShippingCity,
                order.ShippingGovernorate,
                order.ShippingPostalCode),
            order.Notes,
            order.CreatedAt,
            order.PaidAt,
            order.CancelledAt,
            payment is null
                ? null
                : new PaymentSummaryResponse(
                    payment.Id,
                    payment.Status.ToString(),
                    payment.Amount,
                    payment.Currency,
                    payment.CreatedAt,
                    payment.SettledAt,
                    payment.FailureReason));
    }
}
