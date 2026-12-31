using System.Text;

namespace FreshCart.Api.Common;

/// <summary>
/// URL slug generation. Deliberately small and dependency-free so it can be unit tested and
/// shared by categories and products (docs/api-contract.md, POST /api/v1/categories).
/// </summary>
public static class Slug
{
    public const int MaxLength = 140;

    /// <summary>
    /// "Gaming Laptops - 2026!" becomes "gaming-laptops-2026". Non-ASCII characters are
    /// dropped, runs of separators collapse to one dash, and the result is capped at
    /// <see cref="MaxLength"/> characters.
    /// </summary>
    public static string From(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        bool lastWasSeparator = false;

        foreach (char character in value.Trim().ToLowerInvariant())
        {
            if (character is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                builder.Append(character);
                lastWasSeparator = false;
            }
            else if (!lastWasSeparator && builder.Length > 0)
            {
                builder.Append('-');
                lastWasSeparator = true;
            }
        }

        string slug = builder.ToString().Trim('-');
        return slug.Length <= MaxLength ? slug : slug[..MaxLength].Trim('-');
    }
}
