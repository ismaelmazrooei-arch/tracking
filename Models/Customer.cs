using NetTopologySuite.Geometries;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using VisitorTracking.Api.Infrastructure;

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
    [JsonConverter(typeof(Wgs84PointJsonConverter))]
    public Point? Location { get; set; }
    
    public Guid? ZoneId { get; set; }
    public Zone? Zone { get; set; }
    
    public Guid? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore, MaxLength(48)]
    public string CustomerCode { get; set; } = string.Empty;
    [JsonIgnore, MaxLength(80)]
    public string FirstName { get; set; } = string.Empty;
    [JsonIgnore, MaxLength(80)]
    public string LastName { get; set; } = string.Empty;
    [JsonIgnore, MaxLength(200)]
    public string BusinessName { get; set; } = string.Empty;
    [JsonIgnore, MaxLength(20)]
    public string Mobile { get; set; } = string.Empty;
    [JsonIgnore, MaxLength(20)]
    public string PostalCode { get; set; } = string.Empty;
    [JsonIgnore, MaxLength(1000)]
    public string Description { get; set; } = string.Empty;
    [JsonIgnore]
    public Guid? CategoryId { get; set; }
    [JsonIgnore]
    public CustomerCategory? Category { get; set; }
    [JsonIgnore]
    public bool IsActive { get; set; } = true;
    [JsonIgnore]
    public DateTime? DeletedAt { get; set; }
    [JsonIgnore]
    public uint Version { get; set; }
    [JsonIgnore]
    public Guid? AssignedVisitorId { get; set; }
    [JsonIgnore]
    public User? AssignedVisitor { get; set; }
}
