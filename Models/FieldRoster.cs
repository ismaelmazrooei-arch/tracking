using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.Models;

public sealed class Team
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(48)]
    public string Code { get; set; } = string.Empty;
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;
    public Guid? SupervisorId { get; set; }
    public User? Supervisor { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class TeamZoneAssignment
{
    public Guid TeamId { get; set; }
    public Team Team { get; set; } = null!;
    public Guid ZoneId { get; set; }
    public Zone Zone { get; set; } = null!;
}

public sealed class VisitorZoneAssignment
{
    public Guid VisitorId { get; set; }
    public User Visitor { get; set; } = null!;
    public Guid ZoneId { get; set; }
    public Zone Zone { get; set; } = null!;
}
