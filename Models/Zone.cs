using NetTopologySuite.Geometries;
using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.Models;

public class Zone
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    
    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;
    
    [MaxLength(7)] // مثل #FF0000
    public string Color { get; set; } = "#3498db"; 
    
    // محدوده پلی‌گون زون
    public Polygon? Boundary { get; set; }
    
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    
    // ارتباط یک به چند با مشتریان
    public ICollection<Customer> Customers { get; set; } = new List<Customer>();
}