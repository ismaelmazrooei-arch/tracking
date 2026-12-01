using NetTopologySuite.Geometries;
using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.Models;

public class Customer
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    
    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;
    
    [MaxLength(20)]
    public string Phone { get; set; } = string.Empty;
    
    [MaxLength(500)]
    public string Address { get; set; } = string.Empty;
    
    // مختصات جغرافیایی مشتری (برای PostGIS)
    public Point? Location { get; set; }
    
    public Guid? ZoneId { get; set; }
    public Zone? Zone { get; set; }
    
    public Guid? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}