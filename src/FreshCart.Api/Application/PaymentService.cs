using System.Security.Cryptography;
using System.Text;
using FreshCart.Api.Common;
using FreshCart.Api.Contracts;
using FreshCart.Domain;
using FreshCart.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FreshCart.Api.Application;

/// <summary>
/// A sandbox payment gateway. There is no provider call, no card data and no money movement:
/// the outcome is decided by the caller, and the only thing that is real is the state
/// machine (Pending -> Succeeded/Failed, and the order moving to Paid).
/// </summary>
public sealed class PaymentService(
    AppDbContext dbContext,
    IConfiguration configuration,
    TimeProvider timeProvider)
{
    public async Task<(PaymentResponse? Result, string? Error)> CreateIntentAsync(
        Guid userId, Guid orderId, CancellationToken ct)
    {
        var order = await dbContext.Orders
            .Include(candidate => candidate.Items)
            .SingleOrDefaultAsync(candidate => candidate.Id == orderId && candidate.UserId == userId, ct);

        if (order is null)
        {
            return (null, ProblemCodes.NotFound);
        }

        if (order.Status is not OrderStatus.Pending)
        {
            return (null, ProblemCodes.PaymentNotPending);
        }

        var existing = await dbContext.Payments
            .Where(payment => payment.OrderId == orderId && payment.Status == PaymentStatus.Pending)
            .OrderByDescending(payment => payment.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (existing is not null)
        {
            return (ToResponse(existing), null);
        }

        var payment = Payment.Create(
            order.Id,
            $"sbx_{Guid.CreateVersion7():N}",
            order.Total,
            order.Currency);

        dbContext.Payments.Add(payment);
        await dbContext.SaveChangesAsync(ct);

        return (ToResponse(payment), null);
    }

    public async Task<(PaymentResponse? Result, string? Error)> ConfirmAsync(
        Guid userId, Guid paymentId, string outcome, string? sandboxSecret, CancellationToken ct)
    {
        string? expected = configuration["Payment:SandboxSecret"];
        if (string.IsNullOrWhiteSpace(expected) || !SecretMatches(expected, sandboxSecret))
        {
            return (null, ProblemCodes.InvalidSandboxSecret);
        }

        var payment = await dbContext.Payments.SingleOrDefaultAsync(candidate => candidate.Id == paymentId, ct);
        if (payment is null)
        {
            return (null, ProblemCodes.NotFound);
        }

        var order = await dbContext.Orders
            .Include(candidate => candidate.Items)
            .SingleOrDefaultAsync(candidate => candidate.Id == payment.OrderId && candidate.UserId == userId, ct);

        if (order is null)
        {
            return (null, ProblemCodes.NotFound);
        }

        if (payment.Status != PaymentStatus.Pending)
        {
            return (null, ProblemCodes.PaymentAlreadySettled);
        }

        var now = timeProvider.GetUtcNow();
        if (string.Equals(outcome, "succeeded", StringComparison.OrdinalIgnoreCase))
        {
            payment.Succeed(now);
            order.MarkPaid(now);
        }
        else
        {
            payment.Fail(now, "Simulated decline");
        }

        await dbContext.SaveChangesAsync(ct);
        return (ToResponse(payment), null);
    }

    public async Task<PaymentResponse?> GetLatestAsync(Guid userId, Guid orderId, CancellationToken ct)
    {
        bool ownsOrder = await dbContext.Orders
            .AnyAsync(order => order.Id == orderId && order.UserId == userId, ct);

        if (!ownsOrder)
        {
            return null;
        }

        var payment = await dbContext.Payments
            .AsNoTracking()
            .Where(candidate => candidate.OrderId == orderId)
            .OrderByDescending(candidate => candidate.CreatedAt)
            .FirstOrDefaultAsync(ct);

        return payment is null ? null : ToResponse(payment);
    }

    /// <summary>
    /// Compares the sandbox secret without short-circuiting on the first differing byte: a plain
    /// string comparison leaks how much of a guessed secret was right, one request at a time.
    /// </summary>
    private static bool SecretMatches(string expected, string? provided)
    {
        if (provided is null)
        {
            return false;
        }

        byte[] expectedBytes = Encoding.UTF8.GetBytes(expected);
        byte[] providedBytes = Encoding.UTF8.GetBytes(provided);
        return expectedBytes.Length == providedBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    private static PaymentResponse ToResponse(Payment payment) => new(
        payment.Id,
        payment.OrderId,
        payment.Amount,
        payment.Currency,
        payment.Status.ToString(),
        payment.CreatedAt,
        payment.SettledAt,
        payment.FailureReason);
}
