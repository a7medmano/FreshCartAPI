using FreshCart.Domain;
using Xunit;

namespace FreshCart.Tests.Unit.DomainRules;

public sealed class CartAndProductTests
{
    private static readonly Guid ProductId = Guid.CreateVersion7();

    [Fact]
    [Trait("Category", "Unit")]
    public void Adding_the_same_product_twice_increments_one_line()
    {
        var cart = Cart.CreateFor(Guid.CreateVersion7());

        cart.AddOrIncrement(ProductId, 1, availableStock: 10);
        cart.AddOrIncrement(ProductId, 2, availableStock: 10);

        var item = Assert.Single(cart.Items);
        Assert.Equal(3, item.Quantity);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Adding_beyond_stock_is_refused_and_changes_nothing()
    {
        var cart = Cart.CreateFor(Guid.CreateVersion7());

        Assert.Throws<InsufficientStockException>(() => cart.AddOrIncrement(ProductId, 5, availableStock: 2));
        Assert.Empty(cart.Items);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Setting_quantity_to_zero_removes_the_line()
    {
        var cart = Cart.CreateFor(Guid.CreateVersion7());
        cart.AddOrIncrement(ProductId, 2, availableStock: 10);

        cart.SetQuantity(ProductId, 0, availableStock: 10);

        Assert.Empty(cart.Items);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Stock_cannot_go_negative()
    {
        var product = Product.Create("Laptop", "laptop", "A laptop", 1000m, 2, Guid.CreateVersion7());

        product.AdjustStock(-2);
        Assert.Equal(0, product.StockQuantity);

        Assert.Throws<InsufficientStockException>(() => product.AdjustStock(-1));
        Assert.Equal(0, product.StockQuantity);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void A_price_of_zero_or_less_is_rejected()
    {
        Assert.Throws<DomainValidationException>(() =>
            Product.Create("Laptop", "laptop", "A laptop", 0m, 1, Guid.CreateVersion7()));
    }
}
