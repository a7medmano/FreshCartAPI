namespace FreshCart.Api.Domain;

public sealed class Category : AuditableEntity
{
    private Category()
    {
    }

    public string Name { get; private set; } = null!;

    public string Slug { get; private set; } = null!;

    public string? Description { get; private set; }

    public static Category Create(string name, string slug, string? description) =>
        new() { Name = name.Trim(), Slug = slug, Description = description?.Trim() };

    public void Update(string name, string slug, string? description)
    {
        Name = name.Trim();
        Slug = slug;
        Description = description?.Trim();
    }
}
