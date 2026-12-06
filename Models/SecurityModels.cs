namespace VisitorTracking.Api.Models;

public sealed class AuthSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public Guid? SecurityStamp { get; set; }
    public Guid Revision { get; set; } = Guid.NewGuid();
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public sealed class RefreshCredential
{
    public string Hash { get; set; } = string.Empty;
    public Guid SessionId { get; set; }
    public AuthSession Session { get; set; } = null!;
    public DateTime? UsedAt { get; set; }
}

public sealed class RolePermission
{
    public string Role { get; set; } = string.Empty;
    public string Permission { get; set; } = string.Empty;
    public bool Allowed { get; set; }
}

public sealed class SecurityAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ActorId { get; set; }
    public Guid? TargetId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
}
