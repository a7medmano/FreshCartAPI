using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Xunit;

namespace FreshCart.Tests.Integration;

/// <summary>
/// End-to-end behaviour against a real PostgreSQL built from the real migrations. These are the
/// tests that would have caught the admin 403 and the enum 500 without anyone clicking through curl.
/// </summary>
[Collection("postgres")]
public sealed class ApiIntegrationTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Register_login_and_me_work_together()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        string email = UniqueEmail("flow");

        var register = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "Str0ngPass!", fullName = "Flow User" });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Str0ngPass!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        string token = await ReadTokenAsync(login);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var me = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(email, body.GetProperty("email").GetString());
        Assert.Equal("Customer", body.GetProperty("role").GetString());
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Cart_and_checkout_are_anonymous_only_when_they_should_be()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/cart")).StatusCode);

        var (token, _) = await RegisterAsync(client, "anon");
        var productId = await FirstProductIdAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/cart/items")
        {
            Content = JsonContent.Create(new { productId, quantity = 1 }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Checkout_snapshots_prices_decrements_stock_and_clears_the_cart()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        var (token, _) = await RegisterAsync(client, "checkout");
        var product = await FirstProductAsync(client);

        await AddToCartAsync(client, token, product.Id, 2);
        var order = await CheckoutAsync(client, token, Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        var body = await order.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Pending", body.GetProperty("status").GetString());
        Assert.Equal(product.Price * 2 + 50m, body.GetProperty("total").GetDecimal());
        Assert.Equal(product.Price, body.GetProperty("items")[0].GetProperty("unitPrice").GetDecimal());

        var after = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/{product.Id}");
        Assert.Equal(product.Stock - 2, after.GetProperty("stockQuantity").GetInt32());

        var cart = await GetAuthorisedAsync(client, token, "/api/v1/cart");
        Assert.Equal(0, cart.GetProperty("itemCount").GetInt32());
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task The_same_idempotency_key_never_creates_a_second_order()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        var (token, _) = await RegisterAsync(client, "idem");
        var product = await FirstProductAsync(client);
        string key = Guid.NewGuid().ToString();

        await AddToCartAsync(client, token, product.Id, 1);
        var first = await CheckoutAsync(client, token, key);
        var second = await CheckoutAsync(client, token, key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        string? firstId = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        string? secondId = (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        Assert.Equal(firstId, secondId);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Two_customers_racing_for_the_last_unit_never_both_win()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        var product = await ProductBySlugAsync(client, "integration-race-product");
        Assert.Equal(1, product.Stock);

        var (firstToken, _) = await RegisterAsync(client, "race-a");
        var (secondToken, _) = await RegisterAsync(client, "race-b");
        await AddToCartAsync(client, firstToken, product.Id, 1);
        await AddToCartAsync(client, secondToken, product.Id, 1);

        var results = await Task.WhenAll(
            CheckoutAsync(client, firstToken, Guid.NewGuid().ToString()),
            CheckoutAsync(client, secondToken, Guid.NewGuid().ToString()));

        var statuses = results.Select(result => result.StatusCode).OrderBy(status => status).ToArray();
        Assert.Contains(HttpStatusCode.Created, statuses);
        Assert.Contains(statuses, status => status is HttpStatusCode.Conflict);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task A_customer_cannot_use_the_admin_status_endpoint()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        var (token, _) = await RegisterAsync(client, "authz");
        var product = await FirstProductAsync(client);

        await AddToCartAsync(client, token, product.Id, 1);
        var order = await CheckoutAsync(client, token, Guid.NewGuid().ToString());
        string? orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        var attempt = await SendAsync(client, HttpMethod.Patch, $"/api/v1/orders/{orderId}/status", token, new { status = "Paid" });

        Assert.Equal(HttpStatusCode.Forbidden, attempt.StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task A_sandbox_payment_marks_the_order_paid_and_settles_once()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        var (token, _) = await RegisterAsync(client, "pay");
        var product = await FirstProductAsync(client);

        await AddToCartAsync(client, token, product.Id, 1);
        var order = await CheckoutAsync(client, token, Guid.NewGuid().ToString());
        string? orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        var intent = await SendAsync(client, HttpMethod.Post, $"/api/v1/payments/{orderId}/intent", token, new { });
        Assert.Equal(HttpStatusCode.Created, intent.StatusCode);
        string? paymentId = (await intent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paymentId").GetString();

        var wrongSecret = await SendAsync(client, HttpMethod.Post, $"/api/v1/payments/{paymentId}/confirm", token,
            new { outcome = "succeeded" }, secret: "not-the-secret");
        Assert.Equal(HttpStatusCode.Unauthorized, wrongSecret.StatusCode);

        var confirm = await SendAsync(client, HttpMethod.Post, $"/api/v1/payments/{paymentId}/confirm", token,
            new { outcome = "succeeded" }, secret: PostgresFixture.SandboxSecret);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var paid = await GetAuthorisedAsync(client, token, $"/api/v1/orders/{orderId}");
        Assert.Equal("Paid", paid.GetProperty("status").GetString());
        Assert.Equal("Succeeded", paid.GetProperty("paymentStatus").GetString());

        var again = await SendAsync(client, HttpMethod.Post, $"/api/v1/payments/{paymentId}/confirm", token,
            new { outcome = "succeeded" }, secret: PostgresFixture.SandboxSecret);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Cancelling_returns_the_stock()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        var (token, _) = await RegisterAsync(client, "cancel");
        var product = await FirstProductAsync(client);

        await AddToCartAsync(client, token, product.Id, 1);
        var order = await CheckoutAsync(client, token, Guid.NewGuid().ToString());
        string? orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        var afterCheckout = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/{product.Id}");
        Assert.Equal(product.Stock - 1, afterCheckout.GetProperty("stockQuantity").GetInt32());

        var cancel = await SendAsync(client, HttpMethod.Post, $"/api/v1/orders/{orderId}/cancel", token, new { });
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var afterCancel = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/{product.Id}");
        Assert.Equal(product.Stock, afterCancel.GetProperty("stockQuantity").GetInt32());
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task An_admin_can_adjust_stock_and_a_customer_cannot()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        string adminToken = await AdminTokenAsync(client);
        var (customerToken, _) = await RegisterAsync(client, "stock");
        var product = await ProductBySlugAsync(client, "integration-race-product");

        var byCustomer = await SendAsync(client, HttpMethod.Patch, $"/api/v1/products/{product.Id}/stock", customerToken, new { delta = 1 });
        await AssertForbiddenAsync(byCustomer);

        var byAdmin = await SendAsync(client, HttpMethod.Patch, $"/api/v1/products/{product.Id}/stock", adminToken, new { delta = 1 });
        Assert.Equal(HttpStatusCode.OK, byAdmin.StatusCode);
    }

    /// <summary>
    /// The regression pin for the admin-403 bug. One positive and one negative case on every
    /// admin route, because a role check that never matches makes every "customer is refused"
    /// test pass for the wrong reason while no admin can do anything at all.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Every_admin_endpoint_accepts_an_admin_and_rejects_a_customer()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        string adminToken = await AdminTokenAsync(client);
        var (customerToken, _) = await RegisterAsync(client, "adminmatrix");

        // ---- categories: create, update, delete
        string categoryName = "Matrix " + Guid.NewGuid().ToString("N")[..8];
        var createCategory = new { name = categoryName, description = "Created by the admin matrix test." };

        await AssertForbiddenAsync(await SendAsync(client, HttpMethod.Post, "/api/v1/categories", customerToken, createCategory));
        var createdCategory = await SendAsync(client, HttpMethod.Post, "/api/v1/categories", adminToken, createCategory);
        Assert.Equal(HttpStatusCode.Created, createdCategory.StatusCode);
        var categoryId = (await createdCategory.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var updateCategory = new { name = categoryName + " v2", description = "Renamed by the admin matrix test." };
        await AssertForbiddenAsync(await SendAsync(client, HttpMethod.Put, $"/api/v1/categories/{categoryId}", customerToken, updateCategory));
        Assert.Equal(HttpStatusCode.OK,
            (await SendAsync(client, HttpMethod.Put, $"/api/v1/categories/{categoryId}", adminToken, updateCategory)).StatusCode);

        // ---- products: create, update, stock, delete
        var createProduct = new
        {
            name = "Matrix Product",
            description = "A product created by the admin matrix test.",
            price = 250m,
            stockQuantity = 5,
            categoryId,
            imageUrl = (string?)null,
        };

        await AssertForbiddenAsync(await SendAsync(client, HttpMethod.Post, "/api/v1/products", customerToken, createProduct));
        var createdProduct = await SendAsync(client, HttpMethod.Post, "/api/v1/products", adminToken, createProduct);
        Assert.Equal(HttpStatusCode.Created, createdProduct.StatusCode);
        var productId = (await createdProduct.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var updateProduct = new
        {
            name = "Matrix Product v2",
            description = "A product renamed by the admin matrix test.",
            price = 275m,
            categoryId,
            imageUrl = (string?)null,
        };
        await AssertForbiddenAsync(await SendAsync(client, HttpMethod.Put, $"/api/v1/products/{productId}", customerToken, updateProduct));
        Assert.Equal(HttpStatusCode.OK,
            (await SendAsync(client, HttpMethod.Put, $"/api/v1/products/{productId}", adminToken, updateProduct)).StatusCode);

        await AssertForbiddenAsync(await SendAsync(client, HttpMethod.Patch, $"/api/v1/products/{productId}/stock", customerToken, new { delta = 1 }));
        var adjusted = await SendAsync(client, HttpMethod.Patch, $"/api/v1/products/{productId}/stock", adminToken, new { delta = 1 });
        Assert.Equal(HttpStatusCode.OK, adjusted.StatusCode);
        Assert.Equal(6, (await adjusted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("stockQuantity").GetInt32());

        // ---- orders: the admin status machine (a paid order is the only one it will move)
        await AddToCartAsync(client, customerToken, productId, 1);
        var order = await CheckoutAsync(client, customerToken, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        string? orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        var intent = await SendAsync(client, HttpMethod.Post, $"/api/v1/payments/{orderId}/intent", customerToken, new { });
        Assert.Equal(HttpStatusCode.Created, intent.StatusCode);
        string? paymentId = (await intent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paymentId").GetString();
        var confirm = await SendAsync(client, HttpMethod.Post, $"/api/v1/payments/{paymentId}/confirm", customerToken,
            new { outcome = "succeeded" }, secret: PostgresFixture.SandboxSecret);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        await AssertForbiddenAsync(await SendAsync(client, HttpMethod.Patch, $"/api/v1/orders/{orderId}/status", customerToken, new { status = "Processing" }));
        var moved = await SendAsync(client, HttpMethod.Patch, $"/api/v1/orders/{orderId}/status", adminToken, new { status = "Processing" });
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal("Processing", (await moved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        // ---- deletes: a soft-deleted product still holds its category's foreign key, so the
        // category delete is refused with the documented 409 rather than a database error.
        await AssertForbiddenAsync(await SendAsync(client, HttpMethod.Delete, $"/api/v1/products/{productId}", customerToken, new { }));
        Assert.Equal(HttpStatusCode.NoContent,
            (await SendAsync(client, HttpMethod.Delete, $"/api/v1/products/{productId}", adminToken, new { })).StatusCode);

        var stillReferenced = await SendAsync(client, HttpMethod.Delete, $"/api/v1/categories/{categoryId}", adminToken, new { });
        Assert.Equal(HttpStatusCode.Conflict, stillReferenced.StatusCode);
        Assert.Equal("category-not-empty",
            (await stillReferenced.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var emptyCategory = await SendAsync(client, HttpMethod.Post, "/api/v1/categories", adminToken,
            new { name = "Matrix Empty " + Guid.NewGuid().ToString("N")[..8], description = "A category with no products at all." });
        Assert.Equal(HttpStatusCode.Created, emptyCategory.StatusCode);
        var emptyCategoryId = (await emptyCategory.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        await AssertForbiddenAsync(await SendAsync(client, HttpMethod.Delete, $"/api/v1/categories/{emptyCategoryId}", customerToken, new { }));
        Assert.Equal(HttpStatusCode.NoContent,
            (await SendAsync(client, HttpMethod.Delete, $"/api/v1/categories/{emptyCategoryId}", adminToken, new { })).StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Another_customers_order_is_404_not_403()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        var (ownerToken, _) = await RegisterAsync(client, "owner");
        var (strangerToken, _) = await RegisterAsync(client, "stranger");
        var product = await FirstProductAsync(client);

        await AddToCartAsync(client, ownerToken, product.Id, 1);
        var order = await CheckoutAsync(client, ownerToken, Guid.NewGuid().ToString());
        string? orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        // 404, never 403: the API does not tell a stranger that someone else's order exists.
        var read = await SendAsync(client, HttpMethod.Get, $"/api/v1/orders/{orderId}", strangerToken, new { });
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);

        var cancel = await SendAsync(client, HttpMethod.Post, $"/api/v1/orders/{orderId}/cancel", strangerToken, new { });
        Assert.Equal(HttpStatusCode.NotFound, cancel.StatusCode);

        var payments = await SendAsync(client, HttpMethod.Get, $"/api/v1/payments/{orderId}", strangerToken, new { });
        Assert.Equal(HttpStatusCode.NotFound, payments.StatusCode);

        // The owner still sees it, so the 404 is about ownership and not about the order.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Get, $"/api/v1/orders/{orderId}", ownerToken, new { })).StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Reusing_a_rotated_token_kills_the_whole_family()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        string email = UniqueEmail("family");
        var register = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "Str0ngPass!", fullName = "Family User" });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        string? first = (await register.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refreshToken").GetString();

        var rotated = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = first });
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        string? second = (await rotated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refreshToken").GetString();
        Assert.NotEqual(first, second);

        var again = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = second });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        string? third = (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refreshToken").GetString();

        // The replay: a token that was already rotated away comes back. That is the signature of a
        // stolen token, so the whole chain dies - including the newest token the thief would use.
        var replay = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = first });
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal("invalid-token", (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var newest = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = third });
        Assert.Equal(HttpStatusCode.Unauthorized, newest.StatusCode);

        // A fresh login starts a new family and works normally, so the user is inconvenienced once.
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Str0ngPass!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        string? fresh = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refreshToken").GetString();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = fresh })).StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Logout_ends_the_whole_session()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        string email = UniqueEmail("logout");
        var register = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "Str0ngPass!", fullName = "Logout User" });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        string? current = (await register.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refreshToken").GetString();

        // Rotate once, then log out with the newest token: the earlier token in the chain dies too.
        var rotated = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = current });
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        string? newest = (await rotated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refreshToken").GetString();

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/v1/auth/logout", new { refreshToken = newest })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = newest })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = current })).StatusCode);
    }

    /// <summary>
    /// The one journey a reviewer is asked to believe: a new customer registers, browses the
    /// catalogue, fills a cart, checks out and pays in the sandbox, and the order ends up Paid.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task The_whole_customer_journey_ends_with_a_paid_order()
    {
        Skip.IfNot(fixture.Available, $"Set {PostgresFixture.ConnectionVariable} to run integration tests.");

        var client = fixture.Factory.CreateClient();
        string email = UniqueEmail("journey");

        // 1. Register.
        var register = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "Str0ngPass!", fullName = "Journey User" });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        string token = await ReadTokenAsync(register);

        // 2. Browse the catalogue the way the shop page does.
        var page = await client.GetFromJsonAsync<JsonElement>("/api/v1/products?pageSize=10&sort=price");
        Assert.True(page.GetProperty("totalItems").GetInt32() >= 3);
        var product = page.GetProperty("items")[0];
        var productId = product.GetProperty("id").GetGuid();
        int stockBefore = product.GetProperty("stockQuantity").GetInt32();

        // 3. Fill the cart and read it back.
        await AddToCartAsync(client, token, productId, 2);
        var cart = await GetAuthorisedAsync(client, token, "/api/v1/cart");
        Assert.Single(cart.GetProperty("items").EnumerateArray());
        Assert.Equal(2, cart.GetProperty("items")[0].GetProperty("quantity").GetInt32());

        // 4. Check out.
        var order = await CheckoutAsync(client, token, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        var placed = await order.Content.ReadFromJsonAsync<JsonElement>();
        string? orderId = placed.GetProperty("id").GetString();
        Assert.Equal("Pending", placed.GetProperty("status").GetString());
        Assert.StartsWith("FC-", placed.GetProperty("orderNumber").GetString());

        // 5. Pay in the sandbox.
        var intent = await SendAsync(client, HttpMethod.Post, $"/api/v1/payments/{orderId}/intent", token, new { });
        Assert.Equal(HttpStatusCode.Created, intent.StatusCode);
        string? paymentId = (await intent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paymentId").GetString();
        var confirm = await SendAsync(client, HttpMethod.Post, $"/api/v1/payments/{paymentId}/confirm", token,
            new { outcome = "succeeded" }, secret: PostgresFixture.SandboxSecret);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        // 6. The order is Paid, the stock moved, the cart is empty.
        var paid = await GetAuthorisedAsync(client, token, $"/api/v1/orders/{orderId}");
        Assert.Equal("Paid", paid.GetProperty("status").GetString());
        Assert.Equal("Succeeded", paid.GetProperty("paymentStatus").GetString());

        var after = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/{productId}");
        Assert.Equal(stockBefore - 2, after.GetProperty("stockQuantity").GetInt32());

        var emptyCart = await GetAuthorisedAsync(client, token, "/api/v1/cart");
        Assert.Empty(emptyCart.GetProperty("items").EnumerateArray());
    }

    // ------------------------------------------------------------------ helpers

    private static string UniqueEmail(string tag) => $"{tag}-{Guid.NewGuid():N}@freshcart.test";

    private static async Task<string> ReadTokenAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private async Task<(string Token, string Email)> RegisterAsync(HttpClient client, string tag)
    {
        string email = UniqueEmail(tag);
        var response = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "Str0ngPass!", fullName = $"User {tag}" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadTokenAsync(response), email);
    }

    private async Task<string> AdminTokenAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = PostgresFixture.AdminEmail, password = PostgresFixture.AdminPassword });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadTokenAsync(response);
    }

    /// <summary>A refusal has to be the documented problem body, not an empty 403.</summary>
    private static async Task AssertForbiddenAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("forbidden", body.GetProperty("code").GetString());
    }

    private static async Task<JsonElement> GetAuthorisedAsync(HttpClient client, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string path, string token, object body, string? secret = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (secret is not null)
        {
            request.Headers.Add("X-Sandbox-Secret", secret);
        }

        return await client.SendAsync(request);
    }

    private sealed record ProductSnapshot(Guid Id, decimal Price, int Stock);

    private static async Task<ProductSnapshot> FirstProductAsync(HttpClient client)
    {
        var page = await client.GetFromJsonAsync<JsonElement>("/api/v1/products?pageSize=50");
        var item = page.GetProperty("items")[0];
        return new ProductSnapshot(item.GetProperty("id").GetGuid(), item.GetProperty("price").GetDecimal(), item.GetProperty("stockQuantity").GetInt32());
    }

    private static async Task<ProductSnapshot> ProductBySlugAsync(HttpClient client, string slug)
    {
        var product = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/slug/{slug}");
        return new ProductSnapshot(
            product.GetProperty("id").GetGuid(),
            product.GetProperty("price").GetDecimal(),
            product.GetProperty("stockQuantity").GetInt32());
    }

    private static async Task<Guid> FirstProductIdAsync(HttpClient client) => (await FirstProductAsync(client)).Id;

    private static async Task AddToCartAsync(HttpClient client, string token, Guid productId, int quantity)
    {
        var response = await SendAsync(client, HttpMethod.Post, "/api/v1/cart/items", token, new { productId, quantity });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient client, string token, string idempotencyKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new
            {
                shippingAddress = new
                {
                    fullName = "Integration User",
                    phone = "+201113098718",
                    street = "12 El Nasr Street",
                    city = "Cairo",
                    governorate = "Cairo",
                },
                paymentMethod = "Sandbox",
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        return client.SendAsync(request);
    }
}
