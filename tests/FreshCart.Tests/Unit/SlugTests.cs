using FreshCart.Api.Common;
using Xunit;

namespace FreshCart.Tests.Unit;

public sealed class SlugTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("Laptops", "laptops")]
    [InlineData("Gaming Laptops", "gaming-laptops")]
    [InlineData("  ThinkPad X1 Carbon Gen 12  ", "thinkpad-x1-carbon-gen-12")]
    [InlineData("Mobile & Tablets", "mobile-tablets")]
    [InlineData("Cables/Cables/Cables", "cables-cables-cables")]
    [InlineData("2026 Deals", "2026-deals")]
    public void From_produces_a_url_safe_slug(string input, string expected)
    {
        Assert.Equal(expected, Slug.From(input));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("---")]
    [InlineData("لابتوب")] // non-ASCII has no slug form here; an empty slug must be handled by the caller
    public void From_returns_empty_for_values_without_ascii_letters_or_digits(string input)
    {
        Assert.Equal(string.Empty, Slug.From(input));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void From_caps_the_slug_at_the_column_length()
    {
        string slug = Slug.From(new string('a', 500));

        Assert.Equal(Slug.MaxLength, slug.Length);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void From_never_leaves_a_trailing_dash_after_truncation()
    {
        string slug = Slug.From(string.Concat(new string('a', Slug.MaxLength - 1), " tail"));

        Assert.False(slug.EndsWith("-", StringComparison.Ordinal));
    }
}
