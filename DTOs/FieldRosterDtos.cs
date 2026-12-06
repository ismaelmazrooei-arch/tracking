using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace VisitorTracking.Api.DTOs;

public sealed class FieldRosterSearch
{
    [StringLength(100)]
    public string? Search { get; init; }
    public bool? Active { get; init; }
    public Guid? TeamId { get; init; }
    [Range(1, 100000)]
    public int Page { get; init; } = 1;
    [Range(1, 100)]
    public int PageSize { get; init; } = 20;
}

public sealed class TeamInput
{
    [Required, RegularExpression("^[A-Za-z0-9_-]{1,48}$")]
    public string Code { get; init; } = string.Empty;
    [Required, StringLength(100)]
    public string Name { get; init; } = string.Empty;
    public Guid? SupervisorId { get; init; }
    [Required]
    public bool? IsActive { get; init; }
}

public sealed class FieldMemberInput
{
    [Required, StringLength(150)]
    public string FullName { get; init; } = string.Empty;
    [StringLength(20), Phone]
    public string? PhoneNumber { get; init; }
    [Required]
    public bool? IsActive { get; init; }
    public Guid? TeamId { get; init; }
}

public sealed class ZoneAssignmentInput
{
    [Required, MaxLength(200)]
    public Guid[]? ZoneIds { get; init; }
}

public sealed class CustomerVisitorInput
{
    [JsonRequired]
    public Guid? VisitorId { get; init; }
}

public sealed record FieldOption(Guid Id, string Name);

public sealed record FieldMember(Guid Id, string Username, string FullName, string PhoneNumber, bool IsActive,
    Guid? TeamId, string? TeamName, IReadOnlyList<Guid> ZoneIds);

public sealed record TeamDetail(Guid Id, string Code, string Name, bool IsActive, Guid? SupervisorId,
    string? SupervisorName, int VisitorCount, IReadOnlyList<Guid> ZoneIds);

public sealed record FieldOptions(IReadOnlyList<FieldOption> Teams, IReadOnlyList<FieldOption> Supervisors,
    IReadOnlyList<FieldOption> Zones);

public sealed record CustomerVisitorAssignment(Guid? VisitorId, IReadOnlyList<FieldOption> EligibleVisitors);
