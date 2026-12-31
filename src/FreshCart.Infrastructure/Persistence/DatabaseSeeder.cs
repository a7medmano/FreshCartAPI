using FreshCart.Domain;
using FreshCart.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace FreshCart.Infrastructure.Persistence;

/// <summary>
/// Brings a database up to date and gives it a demo catalogue. Idempotent by construction:
/// running it twice changes nothing the second time (docs/architecture.md D12).
/// </summary>
public sealed class DatabaseSeeder(
    AppDbContext dbContext,
    IPasswordHasher passwordHasher,
    IConfiguration configuration,
    ILogger<DatabaseSeeder> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (configuration.GetValue("Database:MigrateOnStartup", false))
        {
            logger.LogInformation("Applying database migrations");
            await dbContext.Database.MigrateAsync(cancellationToken);
        }

        if (!configuration.GetValue("Seed:Enabled", false))
        {
            return;
        }

        await SeedAdminAsync(cancellationToken);
        await SeedCatalogueAsync(cancellationToken);
    }

    private async Task SeedAdminAsync(CancellationToken cancellationToken)
    {
        string? email = configuration["Seed:AdminEmail"];
        string? password = configuration["Seed:AdminPassword"];

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogInformation("No seed admin configured (Seed:AdminEmail / Seed:AdminPassword)");
            return;
        }

        string normalised = email.Trim().ToLowerInvariant();
        if (await dbContext.Users.AnyAsync(user => user.Email == normalised, cancellationToken))
        {
            return;
        }

        dbContext.Users.Add(User.Create(normalised, passwordHasher.Hash(password), "FreshCart Admin", UserRole.Admin));
        await dbContext.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded admin user {Email}", normalised);
    }

    private async Task SeedCatalogueAsync(CancellationToken cancellationToken)
    {
        if (await dbContext.Categories.AnyAsync(cancellationToken))
        {
            return;
        }

        var laptops = Category.Create("Laptops", "laptops", "Portable computers for work and study");
        var phones = Category.Create("Phones", "phones", "Smartphones and accessories");
        var audio = Category.Create("Audio", "audio", "Headphones, earbuds and speakers");
        var accessories = Category.Create("Accessories", "accessories", "Bags, stands, cables and more");

        dbContext.Categories.AddRange(laptops, phones, audio, accessories);

        dbContext.Products.AddRange(
            Product.Create("ThinkPad X1 Carbon Gen 12", "thinkpad-x1-carbon-gen-12",
                "14-inch business ultrabook, 32 GB RAM, 1 TB SSD, 3-year warranty.", 64999.00m, 7, laptops.Id,
                "https://images.unsplash.com/photo-1517336714731-489689fd1ca8"),
            Product.Create("Dell XPS 13 Plus", "dell-xps-13-plus",
                "13.4-inch OLED laptop, Intel Core Ultra 7, 16 GB RAM, 512 GB SSD.", 58999.00m, 5, laptops.Id,
                "https://images.unsplash.com/photo-1593642632823-8f785ba67e45"),
            Product.Create("Lenovo IdeaPad Slim 3", "lenovo-ideapad-slim-3",
                "15.6-inch everyday laptop, Ryzen 5, 8 GB RAM, 256 GB SSD.", 21999.00m, 12, laptops.Id,
                "https://images.unsplash.com/photo-1588872657578-7efd1f1555ed"),
            Product.Create("iPhone 15", "iphone-15",
                "6.1-inch Super Retina XDR, A16 Bionic, 128 GB, dual camera.", 44999.00m, 9, phones.Id,
                "https://images.unsplash.com/photo-1592750475338-74b7b21085ab"),
            Product.Create("Samsung Galaxy S24", "samsung-galaxy-s24",
                "6.2-inch AMOLED, Snapdragon 8 Gen 3, 256 GB, 7 years of updates.", 39999.00m, 6, phones.Id,
                "https://images.unsplash.com/photo-1610945265064-0e34e5519bbf"),
            Product.Create("Xiaomi Redmi Note 13", "xiaomi-redmi-note-13",
                "6.67-inch AMOLED, 108 MP camera, 8 GB RAM, 256 GB storage.", 9999.00m, 20, phones.Id,
                "https://images.unsplash.com/photo-1598327105666-5b89351aff97"),
            Product.Create("Sony WH-1000XM5", "sony-wh-1000xm5",
                "Wireless noise-cancelling over-ear headphones, 30-hour battery.", 15999.00m, 8, audio.Id,
                "https://images.unsplash.com/photo-1618366712010-f4ae9c647dcb"),
            Product.Create("AirPods Pro 2", "airpods-pro-2",
                "Active noise cancellation, adaptive audio, USB-C charging case.", 12999.00m, 15, audio.Id,
                "https://images.unsplash.com/photo-1600294037681-c80b4cb5b434"),
            Product.Create("Anker Soundcore 3", "anker-soundcore-3",
                "Portable Bluetooth speaker, 24-hour playtime, IPX7 waterproof.", 2499.00m, 25, audio.Id,
                "https://images.unsplash.com/photo-1608043152269-423dbba4e7e1"),
            Product.Create("Laptop Backpack 15.6\"", "laptop-backpack-15-6",
                "Water-resistant backpack with a padded laptop sleeve and USB pass-through.", 899.00m, 40, accessories.Id,
                "https://images.unsplash.com/photo-1553062407-98eeb64c6a62"),
            Product.Create("Aluminium Laptop Stand", "aluminium-laptop-stand",
                "Adjustable stand, fits 11-17 inch laptops, folds flat.", 649.00m, 30, accessories.Id,
                "https://images.unsplash.com/photo-1616627561950-9f746e330187"),
            Product.Create("USB-C Hub 7-in-1", "usb-c-hub-7-in-1",
                "HDMI 4K, 2x USB-A, USB-C PD 100 W, SD and microSD readers.", 1299.00m, 35, accessories.Id,
                "https://images.unsplash.com/photo-1625723044792-44de16ccb4e9"));

        await dbContext.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded 4 categories and 12 products");
    }
}
