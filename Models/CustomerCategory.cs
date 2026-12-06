using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.Models;

public sealed class CustomerCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;
    [MaxLength(100)]
    public string NameKey { get; set; } = string.Empty;
}
