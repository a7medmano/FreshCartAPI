namespace FreshCart.Domain;

public sealed class Product : AuditableEntity
{
    private Product()
    {
    }

    public string Name { get; private set; } = null!;

    public string Slug { get; private set; } = null!;

    public string Description { get; private set; } = null!;

    public decimal Price { get; private set; }

    public string Currency { get; private set; } = "EGP";

    public int StockQuantity { get; private set; }

    public Guid CategoryId { get; private set; }

    /// <summary>Navigation for reads; writes go through CategoryId.</summary>
    public Category Category { get; private set; } = null!;

    public string? ImageUrl { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Application-managed optimistic concurrency token (docs/architecture.md D7).</summary>
    public int Version { get; private set; }

    public static Product Create(
        string name,
        string slug,
        string description,
        decimal price,
        int stockQuantity,
        Guid categoryId,
        string? imageUrl = null,
        string currency = "EGP")
    {
        if (price <= 0)
        {
            throw new DomainValidationException("Price must be greater than zero.");
        }

        if (stockQuantity < 0)
        {
            throw new DomainValidationException("Stock quantity cannot be negative.");
        }

        return new Product
        {
            Name = name.Trim(),
            Slug = slug,
            Description = description.Trim(),
            Price = price,
            Currency = currency,
            StockQuantity = stockQuantity,
            CategoryId = categoryId,
            ImageUrl = imageUrl,
        };
    }

    public void Update(string name, string slug, string description, decimal price, Guid categoryId, string? imageUrl)
    {
        if (price <= 0)
        {
            throw new DomainValidationException("Price must be greater than zero.");
        }

        Name = name.Trim();
        Slug = slug;
        Description = description.Trim();
        Price = price;
        CategoryId = categoryId;
        ImageUrl = imageUrl;
    }

    /// <summary>Relative stock change. A negative result is a domain error, never a silent clamp.</summary>
    public void AdjustStock(int delta)
    {
        if (delta < 0 && StockQuantity + delta < 0)
        {
            throw new InsufficientStockException(Id, StockQuantity, -delta);
        }

        StockQuantity += delta;
        Version++;
    }

    public void Deactivate()
    {
        IsActive = false;
        Version++;
    }

    public void BumpVersion() => Version++;
}
