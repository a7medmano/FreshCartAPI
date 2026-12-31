using FreshCart.Api.Common;
using FreshCart.Api.Contracts;
using FreshCart.Domain;
using FreshCart.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FreshCart.Api.Application;

/// <summary>Category and product use cases (docs/api-contract.md sections 6 and 7).</summary>
public sealed class CatalogService(AppDbContext dbContext)
{
    // ------------------------------------------------------------------ categories

    public async Task<IReadOnlyList<CategoryResponse>> ListCategoriesAsync(CancellationToken ct) =>
        await dbContext.Categories
            .AsNoTracking()
            .OrderBy(category => category.Name)
            .Select(category => new CategoryResponse(
                category.Id,
                category.Name,
                category.Slug,
                category.Description,
                category.Products.Count))
            .ToListAsync(ct);

    public async Task<CategoryResponse?> GetCategoryAsync(Guid id, CancellationToken ct) =>
        await dbContext.Categories
            .AsNoTracking()
            .Where(category => category.Id == id)
            .Select(category => new CategoryResponse(
                category.Id,
                category.Name,
                category.Slug,
                category.Description,
                category.Products.Count))
            .SingleOrDefaultAsync(ct);

    public async Task<(CategoryResponse? Result, string? Error)> CreateCategoryAsync(
        CreateCategoryRequest request,
        CancellationToken ct)
    {
        string name = request.Name.Trim();
        if (await NameTakenAsync(name, null, ct))
        {
            return (null, ProblemCodes.DuplicateName);
        }

        string slug = Slug.From(name);
        if (string.IsNullOrEmpty(slug) || await SlugTakenAsync(slug, null, ct))
        {
            return (null, ProblemCodes.DuplicateSlug);
        }

        var entity = Category.Create(name, slug, request.Description);
        dbContext.Categories.Add(entity);
        await dbContext.SaveChangesAsync(ct);

        return (new CategoryResponse(entity.Id, entity.Name, entity.Slug, entity.Description, 0), null);
    }

    public async Task<(CategoryResponse? Result, string? Error)> UpdateCategoryAsync(
        Guid id,
        UpdateCategoryRequest request,
        CancellationToken ct)
    {
        var entity = await dbContext.Categories.SingleOrDefaultAsync(category => category.Id == id, ct);
        if (entity is null)
        {
            return (null, ProblemCodes.NotFound);
        }

        string name = request.Name.Trim();
        if (await NameTakenAsync(name, id, ct))
        {
            return (null, ProblemCodes.DuplicateName);
        }

        string slug = Slug.From(name);
        if (await SlugTakenAsync(slug, id, ct))
        {
            return (null, ProblemCodes.DuplicateSlug);
        }

        entity.Update(name, slug, request.Description);
        await dbContext.SaveChangesAsync(ct);

        int productCount = await dbContext.Products.CountAsync(product => product.CategoryId == id, ct);
        return (new CategoryResponse(entity.Id, entity.Name, entity.Slug, entity.Description, productCount), null);
    }

    public async Task<string?> DeleteCategoryAsync(Guid id, CancellationToken ct)
    {
        var entity = await dbContext.Categories.SingleOrDefaultAsync(category => category.Id == id, ct);
        if (entity is null)
        {
            return ProblemCodes.NotFound;
        }

        // Refused, never cascaded: deleting a category must not delete products or order history.
        // The check ignores the soft-delete filter on purpose: a deactivated product still holds
        // the foreign key, so counting only active products lets the delete through and the
        // database answers with a 500 instead of the documented 409.
        if (await dbContext.Products.IgnoreQueryFilters().AnyAsync(product => product.CategoryId == id, ct))
        {
            return ProblemCodes.CategoryNotEmpty;
        }

        dbContext.Categories.Remove(entity);
        await dbContext.SaveChangesAsync(ct);
        return null;
    }

    // -------------------------------------------------------------------- products

    public async Task<PageResponse<ProductSummaryResponse>> ListProductsAsync(
        string? search,
        Guid? categoryId,
        decimal? minPrice,
        decimal? maxPrice,
        string? sort,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        (page, pageSize) = Paging.Normalise(page, pageSize);

        var query = dbContext.Products
            .AsNoTracking()
            .Include(product => product.Category)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim().ToLower();
            query = query.Where(product =>
                product.Name.ToLower().Contains(term) || product.Description.ToLower().Contains(term));
        }

        if (categoryId is not null)
        {
            query = query.Where(product => product.CategoryId == categoryId);
        }

        if (minPrice is not null)
        {
            query = query.Where(product => product.Price >= minPrice);
        }

        if (maxPrice is not null)
        {
            query = query.Where(product => product.Price <= maxPrice);
        }

        query = sort switch
        {
            "-name" => query.OrderByDescending(product => product.Name),
            "price" => query.OrderBy(product => product.Price),
            "-price" => query.OrderByDescending(product => product.Price),
            "createdAt" => query.OrderBy(product => product.CreatedAt),
            "-createdAt" => query.OrderByDescending(product => product.CreatedAt),
            _ => query.OrderBy(product => product.Name),
        };

        int total = await query.CountAsync(ct);
        var entities = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var items = entities.Select(ToSummary).ToList();
        return Paging.ToResponse(items, page, pageSize, total);
    }

    public async Task<ProductDetailResponse?> GetProductAsync(Guid id, CancellationToken ct)
    {
        var entity = await dbContext.Products
            .AsNoTracking()
            .Include(product => product.Category)
            .SingleOrDefaultAsync(product => product.Id == id, ct);

        return entity is null ? null : ToDetail(entity);
    }

    public async Task<ProductDetailResponse?> GetProductBySlugAsync(string slug, CancellationToken ct)
    {
        var entity = await dbContext.Products
            .AsNoTracking()
            .Include(product => product.Category)
            .SingleOrDefaultAsync(product => product.Slug == slug, ct);

        return entity is null ? null : ToDetail(entity);
    }

    public async Task<(ProductDetailResponse? Result, string? Error)> CreateProductAsync(
        CreateProductRequest request,
        CancellationToken ct)
    {
        if (!await dbContext.Categories.AnyAsync(category => category.Id == request.CategoryId, ct))
        {
            return (null, ProblemCodes.NotFound);
        }

        string slug = Slug.From(request.Name);
        if (await dbContext.Products.IgnoreQueryFilters().AnyAsync(product => product.Slug == slug, ct))
        {
            return (null, ProblemCodes.DuplicateSlug);
        }

        var entity = Product.Create(
            request.Name,
            slug,
            request.Description,
            request.Price,
            request.StockQuantity,
            request.CategoryId,
            request.ImageUrl);

        dbContext.Products.Add(entity);
        await dbContext.SaveChangesAsync(ct);

        return (await GetProductAsync(entity.Id, ct), null);
    }

    public async Task<(ProductDetailResponse? Result, string? Error)> UpdateProductAsync(
        Guid id,
        UpdateProductRequest request,
        CancellationToken ct)
    {
        var entity = await dbContext.Products.SingleOrDefaultAsync(product => product.Id == id, ct);
        if (entity is null)
        {
            return (null, ProblemCodes.NotFound);
        }

        if (!await dbContext.Categories.AnyAsync(category => category.Id == request.CategoryId, ct))
        {
            return (null, ProblemCodes.NotFound);
        }

        string slug = Slug.From(request.Name);
        if (await dbContext.Products.IgnoreQueryFilters()
                .AnyAsync(product => product.Id != id && product.Slug == slug, ct))
        {
            return (null, ProblemCodes.DuplicateSlug);
        }

        entity.Update(request.Name, slug, request.Description, request.Price, request.CategoryId, request.ImageUrl);
        await dbContext.SaveChangesAsync(ct);

        return (await GetProductAsync(entity.Id, ct), null);
    }

    public async Task<(StockResponse? Result, string? Error)> AdjustStockAsync(Guid id, int delta, CancellationToken ct)
    {
        var entity = await dbContext.Products.SingleOrDefaultAsync(product => product.Id == id, ct);
        if (entity is null)
        {
            return (null, ProblemCodes.NotFound);
        }

        try
        {
            entity.AdjustStock(delta);
        }
        catch (InsufficientStockException)
        {
            return (null, ProblemCodes.InsufficientStock);
        }

        await dbContext.SaveChangesAsync(ct);
        return (new StockResponse(entity.Id, entity.StockQuantity, entity.UpdatedAt), null);
    }

    public async Task<string?> DeleteProductAsync(Guid id, CancellationToken ct)
    {
        var entity = await dbContext.Products.SingleOrDefaultAsync(product => product.Id == id, ct);
        if (entity is null)
        {
            return ProblemCodes.NotFound;
        }

        entity.Deactivate();
        await dbContext.SaveChangesAsync(ct);
        return null;
    }

    // --------------------------------------------------------------------- helpers

    private Task<bool> NameTakenAsync(string name, Guid? exceptId, CancellationToken ct)
    {
        string lowered = name.ToLower();
        return dbContext.Categories.AnyAsync(
            category => category.Name.ToLower() == lowered && (exceptId == null || category.Id != exceptId), ct);
    }

    private Task<bool> SlugTakenAsync(string slug, Guid? exceptId, CancellationToken ct) =>
        dbContext.Categories.AnyAsync(
            category => category.Slug == slug && (exceptId == null || category.Id != exceptId), ct);

    private static CategoryRef ToRef(Category category) => new(category.Id, category.Name, category.Slug);

    private static ProductSummaryResponse ToSummary(Product product) => new(
        product.Id,
        product.Name,
        product.Slug,
        product.Price,
        product.Currency,
        product.StockQuantity,
        product.StockQuantity > 0,
        product.ImageUrl,
        ToRef(product.Category));

    private static ProductDetailResponse ToDetail(Product product) => new(
        product.Id,
        product.Name,
        product.Slug,
        product.Description,
        product.Price,
        product.Currency,
        product.StockQuantity,
        product.StockQuantity > 0,
        product.ImageUrl,
        product.IsActive,
        ToRef(product.Category),
        product.CreatedAt,
        product.UpdatedAt);
}
