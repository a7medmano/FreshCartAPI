using Microsoft.AspNetCore.Identity;

namespace FreshCart.Infrastructure.Security;

/// <summary>Hashing and verification of user passwords.</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    bool Verify(string passwordHash, string password);
}

/// <summary>
/// Wraps ASP.NET Core Identity's PBKDF2-HMAC-SHA256 hasher: 100 000 iterations by default, a
/// per-password random salt, and a versioned format so the parameters can be raised later
/// without invalidating existing hashes. No plaintext ever leaves this class.
/// </summary>
public sealed class AspNetPasswordHasher : IPasswordHasher
{
    private readonly PasswordHasher<object> _hasher = new();

    public string Hash(string password) => _hasher.HashPassword(new object(), password);

    public bool Verify(string passwordHash, string password) =>
        _hasher.VerifyHashedPassword(new object(), passwordHash, password) != PasswordVerificationResult.Failed;
}
