using System.ComponentModel.DataAnnotations;

namespace FreshCart.Api.Contracts;

public sealed record ConfirmPaymentRequest(
    [property: Required, RegularExpression("^(succeeded|failed)$")] string Outcome);

public sealed record PaymentResponse(
    Guid PaymentId,
    Guid OrderId,
    decimal Amount,
    string Currency,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SettledAt,
    string? FailureReason);
