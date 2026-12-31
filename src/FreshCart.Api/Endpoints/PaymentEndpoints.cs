using FreshCart.Api.Application;
using FreshCart.Api.Common;
using FreshCart.Api.Contracts;

namespace FreshCart.Api.Endpoints;

public static class PaymentEndpoints
{
    private const string SandboxSecretHeader = "X-Sandbox-Secret";

    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/payments").WithTags("Payments (sandbox)").RequireAuthorization();

        group.MapPost("/{orderId:guid}/intent", async (
                Guid orderId, HttpContext http, PaymentService payments, CancellationToken ct) =>
            {
                var userId = http.User.UserId();
                if (userId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                var (result, error) = await payments.CreateIntentAsync(userId.Value, orderId, ct);
                return error switch
                {
                    null => Results.Created($"/api/v1/payments/{orderId}", result),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "Order not found."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "This order is not waiting for payment."),
                };
            })
            .WithName("CreatePaymentIntent")
            .WithSummary("Start a sandbox payment for an order (the amount is the order total)")
            .Produces<PaymentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{paymentId:guid}/confirm", async (
                Guid paymentId,
                ConfirmPaymentRequest request,
                HttpContext http,
                PaymentService payments,
                CancellationToken ct) =>
            {
                if (Validation.Validate(request, http) is { } invalid)
                {
                    return invalid;
                }

                var userId = http.User.UserId();
                if (userId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                string? secret = http.Request.Headers[SandboxSecretHeader].FirstOrDefault();
                var (result, error) = await payments.ConfirmAsync(userId.Value, paymentId, request.Outcome, secret, ct);

                return error switch
                {
                    null => Results.Ok(result),
                    ProblemCodes.InvalidSandboxSecret => Problems.Create(http, StatusCodes.Status401Unauthorized, error,
                        $"A valid {SandboxSecretHeader} header is required for the sandbox gateway."),
                    ProblemCodes.NotFound => Problems.Create(http, StatusCodes.Status404NotFound, error, "Payment not found."),
                    _ => Problems.Create(http, StatusCodes.Status409Conflict, error, "This payment is already settled."),
                };
            })
            .WithName("ConfirmPayment")
            .WithSummary("Simulate the gateway outcome (sandbox only)")
            .Produces<PaymentResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/{orderId:guid}", async (
                Guid orderId, HttpContext http, PaymentService payments, CancellationToken ct) =>
            {
                var userId = http.User.UserId();
                if (userId is null)
                {
                    return Problems.Create(http, StatusCodes.Status401Unauthorized, ProblemCodes.Unauthorized, "No user in token.");
                }

                var payment = await payments.GetLatestAsync(userId.Value, orderId, ct);
                return payment is null
                    ? Problems.Create(http, StatusCodes.Status404NotFound, ProblemCodes.NotFound, "No payment for this order yet.")
                    : Results.Ok(payment);
            })
            .WithName("GetPayment")
            .Produces<PaymentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
