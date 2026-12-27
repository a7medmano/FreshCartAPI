namespace FreshCart.Api.Domain;

public sealed class Cart : AuditableEntity
{
    private readonly List<CartItem> _items = [];

    private Cart()
    {
    }

    public Guid UserId { get; private set; }

    public IReadOnlyCollection<CartItem> Items => _items;

    public static Cart CreateFor(Guid userId) => new() { UserId = userId };

    /// <summary>Adds a line, or increments the existing one. Quantity is always absolute-positive.</summary>
    public CartItem AddOrIncrement(Guid productId, int quantity, int availableStock)
    {
        if (quantity <= 0)
        {
            throw new DomainValidationException("Quantity must be greater than zero.");
        }

        var existing = _items.FirstOrDefault(item => item.ProductId == productId);
        var target = (existing?.Quantity ?? 0) + quantity;
        if (target > availableStock)
        {
            throw new InsufficientStockException(productId, availableStock, target);
        }

        if (existing is not null)
        {
            existing.SetQuantity(target);
            return existing;
        }

        var item = CartItem.Create(Id, productId, quantity);
        _items.Add(item);
        return item;
    }

    public void SetQuantity(Guid productId, int quantity, int availableStock)
    {
        var existing = _items.FirstOrDefault(item => item.ProductId == productId)
            ?? throw new DomainValidationException($"Product {productId} is not in the cart.");

        if (quantity == 0)
        {
            _items.Remove(existing);
            return;
        }

        if (quantity > availableStock)
        {
            throw new InsufficientStockException(productId, availableStock, quantity);
        }

        existing.SetQuantity(quantity);
    }

    public void Remove(Guid productId)
    {
        var existing = _items.FirstOrDefault(item => item.ProductId == productId)
            ?? throw new DomainValidationException($"Product {productId} is not in the cart.");

        _items.Remove(existing);
    }

    public void Clear() => _items.Clear();
}

public sealed class CartItem : AuditableEntity
{
    private CartItem()
    {
    }

    public Guid CartId { get; private set; }

    public Guid ProductId { get; private set; }

    public int Quantity { get; private set; }

    public static CartItem Create(Guid cartId, Guid productId, int quantity) =>
        new() { CartId = cartId, ProductId = productId, Quantity = quantity };

    public void SetQuantity(int quantity) => Quantity = quantity;
}
