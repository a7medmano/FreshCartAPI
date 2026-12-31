using FreshCart.Api.Application;
using FreshCart.Api.Common;
using FreshCart.Api.Contracts;
using FreshCart.Domain;

namespace FreshCart.Api.Endpoints;

public static class CatalogEndpoints
{
    private const string AdminRole = nameof(UserRole.Admin);

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        MapCategories(app);
        MapProducts(app);
        return app;
    }

    private static IResult Invalid(HttpContext http, string field, string message)
    {
        http.Items[ProblemCodes.ItemKey] = ProblemCodes.ValidationFailed;
        return Results.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [message] },
            title: "One or more validation errors occurred.",
            type: ProblemCodes.Type(ProblemCodes.ValidationFailed),
            statusCode: StatusCodes.Status400BadRequest);
    }

    private static void MapCategories(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/categories").WithTags("Categories");

        group.MapGet("/", async (CatalogService catalog, CancellationToken ct) =>
                Results.Ok(await catalog.ListCategoriesAsync(ct)))
            .WithName("ListCategories")
            .WithSummary("List categories with product counts")
            .Produces<IReadOnlyList<CategoryResponse>>();

        group.MapGet("/{id:guid}", async (Guid id, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                var category = await catalog.GetCategoryAsync(id, ct);
                return category is null
                    ? Problems.Create(http, StatusCodes.Status404NotFound, ProblemCodes.NotFound, "Category not found.")
                    : Results.Ok(category);
            })
            .WithName("GetCategory")
            .Produces<CategoryResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", async (
                CreateCategoryRequest request, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                if (Validation.Validate(request, http) is { } invalid)
                {
                    return invalid;
                }

                var (result, error) = await catalog.CreateCategoryAsync(request, ct);
                if (error is not null)
                {
                    return error == ProblemCodes.DuplicateName
                        ? Problems.Create(http, StatusCodes.Status409Conflict, error, "A category with this name already exists.")
                        : Problems.Create(http, StatusCodes.Status409Conflict, error, "A category with this slug already exists.");
                }

                return Results.Created($"/api/v1/categories/{result!.Id}", result);
            })
            .WithName("CreateCategory")
            .RequireAuthorization(policy => policy.RequireRole(AdminRole))
            .Produces<CategoryResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{id:guid}", async (
                Guid id, UpdateCategoryRequest request, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                if (Validation.Validate(request, http) is { } invalid)
                {
                    return invalid;
                }

                var (result, error) = await catalog.UpdateCategoryAsync(id, request, ct);
                return error switch
                {
                    null => Results.Ok(result),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "Category not found."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "A category with this name already exists."),
                };
            })
            .WithName("UpdateCategory")
            .RequireAuthorization(policy => policy.RequireRole(AdminRole))
            .Produces<CategoryResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", async (Guid id, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                string? error = await catalog.DeleteCategoryAsync(id, ct);
                return error switch
                {
                    null => Results.NoContent(),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "Category not found."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error,
                        "This category still has products; move or delete them first."),
                };
            })
            .WithName("DeleteCategory")
            .RequireAuthorization(policy => policy.RequireRole(AdminRole))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapProducts(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/products").WithTags("Products");

        group.MapGet("/", async (
                string? search,
                Guid? categoryId,
                decimal? minPrice,
                decimal? maxPrice,
                string? sort,
                int? page,
                int? pageSize,
                HttpContext http,
                CatalogService catalog,
                CancellationToken ct) =>
            {
                string[] allowedSorts = ["name", "-name", "price", "-price", "createdAt", "-createdAt"];
                if (sort is not null && !allowedSorts.Contains(sort))
                {
                    return Invalid(http, "sort", $"sort must be one of: {string.Join(", ", allowedSorts)}.");
                }

                if (minPrice is not null && maxPrice is not null && minPrice > maxPrice)
                {
                    return Invalid(http, "maxPrice", "maxPrice must be greater than or equal to minPrice.");
                }

                var result = await catalog.ListProductsAsync(
                    search, categoryId, minPrice, maxPrice, sort, page ?? 1, pageSize ?? Paging.DefaultPageSize, ct);

                return Results.Ok(result);
            })
            .WithName("ListProducts")
            .WithSummary("Search, filter, sort and page the catalogue")
            .Produces<PageResponse<ProductSummaryResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/{id:guid}", async (Guid id, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                var product = await catalog.GetProductAsync(id, ct);
                return product is null
                    ? Problems.Create(http, StatusCodes.Status404NotFound, ProblemCodes.NotFound, "Product not found.")
                    : Results.Ok(product);
            })
            .WithName("GetProduct")
            .Produces<ProductDetailResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/slug/{slug}", async (string slug, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                var product = await catalog.GetProductBySlugAsync(slug, ct);
                return product is null
                    ? Problems.Create(http, StatusCodes.Status404NotFound, ProblemCodes.NotFound, "Product not found.")
                    : Results.Ok(product);
            })
            .WithName("GetProductBySlug")
            .Produces<ProductDetailResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", async (
                CreateProductRequest request, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                if (Validation.Validate(request, http) is { } invalid)
                {
                    return invalid;
                }

                var (result, error) = await catalog.CreateProductAsync(request, ct);
                return error switch
                {
                    null => Results.Created($"/api/v1/products/{result!.Id}", result),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status400BadRequest, ProblemCodes.ValidationFailed,
                        "The category does not exist."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "A product with this slug already exists."),
                };
            })
            .WithName("CreateProduct")
            .RequireAuthorization(policy => policy.RequireRole(AdminRole))
            .Produces<ProductDetailResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{id:guid}", async (
                Guid id, UpdateProductRequest request, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                if (Validation.Validate(request, http) is { } invalid)
                {
                    return invalid;
                }

                var (result, error) = await catalog.UpdateProductAsync(id, request, ct);
                return error switch
                {
                    null => Results.Ok(result),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "Product or category not found."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "A product with this slug already exists."),
                };
            })
            .WithName("UpdateProduct")
            .RequireAuthorization(policy => policy.RequireRole(AdminRole))
            .Produces<ProductDetailResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPatch("/{id:guid}/stock", async (
                Guid id, AdjustStockRequest request, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                if (Validation.Validate(request, http) is { } invalid)
                {
                    return invalid;
                }

                var (result, error) = await catalog.AdjustStockAsync(id, request.Delta, ct);
                return error switch
                {
                    null => Results.Ok(result),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "Product not found."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "Stock cannot go below zero."),
                };
            })
            .WithName("AdjustProductStock")
            .RequireAuthorization(policy => policy.RequireRole(AdminRole))
            .Produces<StockResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", async (Guid id, HttpContext http, CatalogService catalog, CancellationToken ct) =>
            {
                string? error = await catalog.DeleteProductAsync(id, ct);
                return error is null
                    ? Results.NoContent()
                    : Problems.Create(http, StatusCodes.Status404NotFound, error, "Product not found.");
            })
            .WithName("DeleteProduct")
            .RequireAuthorization(policy => policy.RequireRole(AdminRole))
            .Produces(StatusCodes.Status204NoContent);
    }
}
