namespace FreshCart.Domain;

public sealed class Category : AuditableEntity
{
    private Category()
    {
    }

    public string Name { get; private set; } = null!;

    public string Slug { get; private set; } = null!;

    public string? Description { get; private set; }

    /// <summary>Navigation for counts; a category is never deleted while products reference it.</summary>
    public ICollection<Product> Products { get; private set; } = new List<Product>();

    public static Category Create(string name, string slug, string? description) =>
        new() { Name = name.Trim(), Slug = slug, Description = description?.Trim() };

    public void Update(string name, string slug, string? description)
    {
        Name = name.Trim();
        Slug = slug;
        Description = description?.Trim();
    }
}
