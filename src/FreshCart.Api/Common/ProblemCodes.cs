namespace FreshCart.Api.Common;

/// <summary>
/// Stable error identifiers shared with the Angular client.
/// The client branches on the <c>code</c> extension (or the suffix of <c>type</c>),
/// never on the English <c>detail</c> text. See docs/api-contract.md section 3.
/// </summary>
public static class ProblemCodes
{
    /// <summary>HttpContext.Items key carrying the code for the problem-details customiser.</summary>
    public const string ItemKey = "freshcart.problem-code";

    public const string ValidationFailed = "validation-failed";
    public const string InvalidCredentials = "invalid-credentials";
    public const string Unauthorized = "unauthorized";
    public const string TokenExpired = "token-expired";
    public const string InvalidToken = "invalid-token";
    public const string Forbidden = "forbidden";
    public const string NotFound = "not-found";
    public const string DuplicateEmail = "duplicate-email";
    public const string DuplicateName = "duplicate-name";
    public const string DuplicateSlug = "duplicate-slug";
    public const string CategoryNotEmpty = "category-not-empty";
    public const string InsufficientStock = "insufficient-stock";
    public const string ProductUnavailable = "product-unavailable";
    public const string CartEmpty = "cart-empty";
    public const string InvalidStatusTransition = "invalid-status-transition";
    public const string ConcurrentUpdate = "concurrent-update";
    public const string PaymentAlreadySettled = "payment-already-settled";
    public const string PaymentNotPending = "payment-not-pending";
    public const string InvalidSandboxSecret = "invalid-sandbox-secret";
    public const string RateLimited = "rate-limited";
    public const string Internal = "internal";
    public const string ServiceUnavailable = "service-unavailable";

    /// <summary>URN form of an error code: stable, and it cannot 404 like a guessed URL.</summary>
    public static string Type(string code) => $"urn:freshcart:error:{code}";
}
