using FreshCart.Api.Application;
using FreshCart.Api.Common;
using FreshCart.Api.Contracts;
using FreshCart.Domain;

namespace FreshCart.Api.Endpoints;

public static class OrderEndpoints
{
    private const string AdminRole = nameof(UserRole.Admin);

    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/orders").WithTags("Orders").RequireAuthorization();

        group.MapPost("/", async (
                CreateOrderRequest request,
                HttpContext http,
                OrderService orders,
                CancellationToken ct) =>
            {
                if (Validation.Validate(request, http) is { } invalid)
                {
                    return invalid;
                }

                var userId = http.User.UserId();
                if (userId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                string? key = http.Request.Headers["Idempotency-Key"].FirstOrDefault();
                var (result, error, replayed) = await orders.CheckoutAsync(userId.Value, request, key, ct);

                return error switch
                {
                    null when replayed => Results.Ok(result),
                    null => Results.Created($"/api/v1/orders/{result!.Id}", result),
                    ProblemCodes.CartEmpty => Problems.Create(http, StatusCodes.Status409Conflict, error, "The cart is empty."),
                    ProblemCodes.ProductUnavailable => Problems.Create(http, StatusCodes.Status409Conflict, error, "A product in the cart is no longer available."),
                    ProblemCodes.InsufficientStock => Problems.Create(http, StatusCodes.Status409Conflict, error, "A product in the cart does not have enough stock."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "The order could not be completed; retry."),
                };
            })
            .WithName("CreateOrder")
            .WithSummary("Checkout: cart to order")
            .Produces<OrderResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/", async (
                bool? all, string? status, int? page, int? pageSize, HttpContext http, OrderService orders, CancellationToken ct) =>
            {
                var userId = http.User.UserId();
                if (userId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                // all=true is admin-only; a customer asking for it silently gets their own orders.
                bool includeAll = all == true && http.User.IsAdmin();
                var result = await orders.ListAsync(
                    userId.Value, includeAll, status, page ?? 1, pageSize ?? Paging.DefaultPageSize, ct);

                return Results.Ok(result);
            })
            .WithName("ListOrders")
            .Produces<PageResponse<OrderSummaryResponse>>();

        group.MapGet("/{id:guid}", async (Guid id, HttpContext http, OrderService orders, CancellationToken ct) =>
            {
                var userId = http.User.UserId();
                if (userId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                var order = await orders.GetAsync(userId.Value, id, http.User.IsAdmin(), ct);
                return order is null
                    ? Problems.Create(http, StatusCodes.Status404NotFound, ProblemCodes.NotFound, "Order not found.")
                    : Results.Ok(order);
            })
            .WithName("GetOrder")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/cancel", async (
                Guid id, HttpContext http, OrderService orders, CancellationToken ct) =>
            {
                var userId = http.User.UserId();
                if (userId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                var (result, error) = await orders.CancelAsync(userId.Value, id, http.User.IsAdmin(), ct);
                return error switch
                {
                    null => Results.Ok(result),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "Order not found."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "This order can no longer be cancelled."),
                };
            })
            .WithName("CancelOrder")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPatch("/{id:guid}/status", async (
                Guid id, UpdateOrderStatusRequest request, HttpContext http, OrderService orders, CancellationToken ct) =>
            {
                if (Validation.Validate(request, http) is { } invalid)
                {
                    return invalid;
                }

                var adminId = http.User.UserId();
                if (adminId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                var (result, error) = await orders.UpdateStatusAsync(id, request, adminId.Value, ct);
                return error switch
                {
                    null => Results.Ok(result),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "Order not found."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "That status change is not allowed."),
                };
            })
            .WithName("UpdateOrderStatus")
            .RequireAuthorization(policy => policy.RequireRole(AdminRole))
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
