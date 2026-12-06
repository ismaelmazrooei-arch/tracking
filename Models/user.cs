using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.Models;

public class User
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    
    [Required]
    [MaxLength(100)]
    public string Username { get; set; } = string.Empty;
    
    [Required]
    public string PasswordHash { get; set; } = string.Empty;
    
    [MaxLength(150)]
    public string FullName { get; set; } = string.Empty;
    
    [MaxLength(20)]
    public string PhoneNumber { get; set; } = string.Empty;
    
    public string Role { get; set; } = "Visitor"; // Admin, Supervisor, Visitor
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    public Guid Revision { get; set; }
    public Guid? SecurityStamp { get; set; }
    public Guid? TeamId { get; set; }
    public Team? Team { get; set; }
}
