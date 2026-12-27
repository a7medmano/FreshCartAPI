using FreshCart.Api.Application;
using FreshCart.Api.Common;
using FreshCart.Api.Contracts;

namespace FreshCart.Api.Endpoints;

public static class CartEndpoints
{
    public static IEndpointRouteBuilder MapCartEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/cart").WithTags("Cart").RequireAuthorization();

        group.MapGet("/", async (HttpContext http, CartService carts, CancellationToken ct) =>
            {
                var userId = http.User.UserId();
                return userId is null
                    ? Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.")
                    : Results.Ok(await carts.GetCartAsync(userId.Value, ct));
            })
            .WithName("GetCart")
            .Produces<CartResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/items", async (
                AddCartItemRequest request, HttpContext http, CartService carts, CancellationToken ct) =>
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

                var (result, error) = await carts.AddItemAsync(userId.Value, request, ct);
                return error switch
                {
                    null => Results.Ok(result),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "Product not found."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "Not enough stock for that quantity."),
                };
            })
            .WithName("AddCartItem")
            .Produces<CartResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/items/{productId:guid}", async (
                Guid productId, UpdateCartItemRequest request, HttpContext http, CartService carts, CancellationToken ct) =>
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

                var (result, error) = await carts.SetQuantityAsync(userId.Value, productId, request.Quantity, ct);
                return error switch
                {
                    null => Results.Ok(result),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "That product is not in the cart."),
                    ProblemCodes.ProductUnavailable => Problems.Create(http, StatusCodes.Status409Conflict, error, "The product is no longer available."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "Not enough stock for that quantity."),
                };
            })
            .WithName("UpdateCartItem")
            .Produces<CartResponse>();

        group.MapDelete("/items/{productId:guid}", async (
                Guid productId, HttpContext http, CartService carts, CancellationToken ct) =>
            {
                var userId = http.User.UserId();
                if (userId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                var (result, error) = await carts.RemoveItemAsync(userId.Value, productId, ct);
                return error is null
                    ? Results.Ok(result)
                    : Problems.Create(http, StatusCodes.Status404NotFound, error, "That product is not in the cart.");
            })
            .WithName("RemoveCartItem")
            .Produces<CartResponse>();

        group.MapDelete("/", async (HttpContext http, CartService carts, CancellationToken ct) =>
            {
                var userId = http.User.UserId();
                if (userId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                await carts.ClearAsync(userId.Value, ct);
                return Results.NoContent();
            })
            .WithName("ClearCart")
            .Produces(StatusCodes.Status204NoContent);

        return app;
    }
}
