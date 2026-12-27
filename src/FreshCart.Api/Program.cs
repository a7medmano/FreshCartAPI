using FreshCart.Api.Common;
using FreshCart.Api.Endpoints;
using FreshCart.Api.Infrastructure.Persistence;
using FreshCart.Api.Infrastructure.Security;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// Cross-cutting services
// ---------------------------------------------------------------------------

// Every error leaves as RFC 7807 with a stable `code` and the request's traceId.
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        var http = context.HttpContext;
        context.ProblemDetails.Instance ??= http.Request.Path;
        context.ProblemDetails.Extensions["traceId"] = http.TraceIdentifier;

        if (http.Items.TryGetValue(ProblemCodes.ItemKey, out var value) && value is string code)
        {
            context.ProblemDetails.Extensions["code"] = code;
        }
    };
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddOpenApi("v1");
builder.Services.AddPersistence(builder.Configuration);
builder.Services.AddJwtAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddApiRateLimiting(builder.Configuration);
builder.Services.AddSpaCors(builder.Configuration);

builder.Services
    .AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", HealthStatus.Unhealthy, tags: ["ready"]);

var app = builder.Build();

// ---------------------------------------------------------------------------
// Pipeline (order matters: correlation id first so errors and logs carry it)
// ---------------------------------------------------------------------------
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseCors(CorsPolicies.Spa);
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// ---------------------------------------------------------------------------
// Endpoints
// ---------------------------------------------------------------------------
app.MapHealthEndpoints();
app.MapOpenApi();

if (app.Environment.IsDevelopment())
{
    // Human-readable API reference generated from the OpenAPI document.
    app.MapScalarApiReference();
}

app.Run();

/// <summary>Entry point marker used by the integration test host (WebApplicationFactory).</summary>
public partial class Program;
