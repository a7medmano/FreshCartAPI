namespace FreshCart.Api.Domain;

/// <summary>
/// A sandbox payment attempt. There is no gateway call: <see cref="Succeed"/> and
/// <see cref="Fail"/> are the simulated outcomes (docs/api-contract.md section 10).
/// </summary>
public sealed class Payment : AuditableEntity
{
    private Payment()
    {
    }

    public Guid OrderId { get; private set; }

    public string Provider { get; private set; } = "Sandbox";

    public string ProviderReference { get; private set; } = null!;

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = "EGP";

    public PaymentStatus Status { get; private set; } = PaymentStatus.Pending;

    public string? FailureReason { get; private set; }

    public DateTimeOffset? SettledAt { get; private set; }

    public static Payment Create(Guid orderId, string providerReference, decimal amount, string currency) =>
        new()
        {
            OrderId = orderId,
            ProviderReference = providerReference,
            Amount = amount,
            Currency = currency,
        };

    public void Succeed(DateTimeOffset now)
    {
        EnsurePending();
        Status = PaymentStatus.Succeeded;
        SettledAt = now;
    }

    public void Fail(DateTimeOffset now, string? reason)
    {
        EnsurePending();
        Status = PaymentStatus.Failed;
        FailureReason = reason;
        SettledAt = now;
    }

    public void Refund()
    {
        if (Status != PaymentStatus.Succeeded)
        {
            throw new DomainValidationException("Only a succeeded payment can be refunded.");
        }

        Status = PaymentStatus.Refunded;
    }

    private void EnsurePending()
    {
        if (Status != PaymentStatus.Pending)
        {
            throw new DomainValidationException($"Payment is already {Status}.");
        }
    }
}
