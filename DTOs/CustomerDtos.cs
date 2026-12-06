using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.DTOs;

public sealed class CustomerInput
{
    [Required, RegularExpression("^[a-zA-Z0-9_-]{1,48}$")]
    public string CustomerCode { get; init; } = string.Empty;
    [StringLength(80)]
    public string? FirstName { get; init; }
    [StringLength(80)]
    public string? LastName { get; init; }
    [StringLength(200)]
    public string? BusinessName { get; init; }
    [StringLength(20), Phone]
    public string? Mobile { get; init; }
    [StringLength(20), Phone]
    public string? Phone { get; init; }
    [StringLength(500)]
    public string? Address { get; init; }
    [StringLength(20)]
    public string? PostalCode { get; init; }
    public Guid? CategoryId { get; init; }
    [StringLength(1000)]
    public string? Description { get; init; }
    [Required, Range(-90, 90)]
    public double? Latitude { get; init; }
    [Required, Range(-180, 180)]
    public double? Longitude { get; init; }
    [Required]
    public bool? IsActive { get; init; }
}

public sealed class CustomerSearch
{
    [StringLength(100)]
    public string? Search { get; init; }
    public bool? Active { get; init; }
    public Guid? CategoryId { get; init; }
    public Guid? ZoneId { get; init; }
    public bool Unassigned { get; init; }
    [RegularExpression("^(-?code|-?name|-?created)$")]
    public string Sort { get; init; } = "code";
    [Range(1, 100000)]
    public int Page { get; init; } = 1;
    [Range(1, 100)]
    public int PageSize { get; init; } = 20;
}

public sealed record CustomerSummary(Guid Id, string CustomerCode, string Name, string? CategoryName, string? ZoneName,
    bool IsActive, DateTime CreatedAt);

public sealed record CustomerDetail(CustomerSummary Customer, string FirstName, string LastName, string BusinessName,
    string Mobile, string Phone, string Address, string PostalCode, Guid? CategoryId, Guid? ZoneId, string Description,
    double? Latitude, double? Longitude, FieldOption? AssignedVisitor);

public sealed record CategoryInput([Required, StringLength(100)] string Name);
public sealed record CategorySummary(Guid Id, string Name);
public sealed record CustomerZoneOption(Guid Id, string Name);
public sealed record CustomerMarker(Guid Id, string Name, double Latitude, double Longitude);
