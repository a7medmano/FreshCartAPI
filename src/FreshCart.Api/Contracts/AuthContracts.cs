using System.ComponentModel.DataAnnotations;

namespace FreshCart.Api.Contracts;

public sealed record RegisterRequest(
    [property: Required, EmailAddress, MaxLength(256)] string Email,
    [property: Required, MinLength(8), MaxLength(72)] string Password,
    [property: Required, MinLength(2), MaxLength(200)] string FullName);

public sealed record LoginRequest(
    [property: Required, EmailAddress] string Email,
    [property: Required] string Password);

public sealed record RefreshRequest(
    [property: Required] string RefreshToken);

public sealed record UserResponse(
    Guid Id,
    string Email,
    string FullName,
    string Role,
    DateTimeOffset CreatedAt);

/// <summary>The token envelope from docs/api-contract.md section 4.3. <c>ExpiresIn</c> is seconds.</summary>
public sealed record AuthResponse(
    string AccessToken,
    string RefreshToken,
    string TokenType,
    int ExpiresIn,
    UserResponse User);
