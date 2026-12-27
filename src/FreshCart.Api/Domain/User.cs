namespace FreshCart.Api.Domain;

public sealed class User : AuditableEntity
{
    private User()
    {
    }

    public string Email { get; private set; } = null!;

    public string PasswordHash { get; private set; } = null!;

    public string FullName { get; private set; } = null!;

    public UserRole Role { get; private set; }

    public static User Create(string email, string passwordHash, string fullName, UserRole role = UserRole.Customer)
    {
        return new User
        {
            // Stored lowercase: SQL Server collation is case-insensitive, PostgreSQL is not.
            Email = email.Trim().ToLowerInvariant(),
            PasswordHash = passwordHash,
            FullName = fullName.Trim(),
            Role = role,
        };
    }

    public void ChangePassword(string passwordHash) => PasswordHash = passwordHash;

    public void Rename(string fullName) => FullName = fullName.Trim();
}
