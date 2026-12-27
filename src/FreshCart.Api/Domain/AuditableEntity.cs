namespace FreshCart.Api.Domain;

/// <summary>
/// Identity and audit stamps shared by every aggregate. Ids are generated in the application
/// (UUID v7: sortable, and identical on SQL Server and PostgreSQL) - see
/// docs/architecture.md section 8.
/// </summary>
public abstract class AuditableEntity
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7();

    public DateTimeOffset CreatedAt { get; internal set; }

    public DateTimeOffset UpdatedAt { get; internal set; }
}
