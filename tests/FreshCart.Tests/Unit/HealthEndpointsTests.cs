using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace FreshCart.Tests.Unit;

public sealed class HealthEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    [Trait("Category", "Unit")]
    public async Task Liveness_returns_healthy_without_touching_the_database()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthBody>();
        Assert.NotNull(body);
        Assert.Equal("Healthy", body!.Status);
        Assert.Empty(body.Checks);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task Every_response_carries_a_correlation_id()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        Assert.True(response.Headers.Contains("X-Correlation-Id"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task A_supplied_correlation_id_is_echoed()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("X-Correlation-Id", "test-correlation-123");

        var response = await client.SendAsync(request);

        Assert.Equal("test-correlation-123", response.Headers.GetValues("X-Correlation-Id").Single());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task The_openapi_document_is_served()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"openapi\": \"3", document, StringComparison.Ordinal);
        Assert.Contains("\"paths\"", document, StringComparison.Ordinal);
    }

    private sealed record HealthBody(string Status, IReadOnlyList<object> Checks);
}
