using Microsoft.EntityFrameworkCore.Storage;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public interface IFieldRosterRepository
{
    FieldScope Scope { get; }
    Task<SecurityPage<FieldMember>> ListMembersAsync(bool supervisors, FieldRosterSearch filters, CancellationToken ct);
    Task<FieldMember?> ReadMemberAsync(Guid id, bool supervisor, CancellationToken ct);
    Task<SecurityPage<TeamDetail>> ListTeamsAsync(FieldRosterSearch filters, CancellationToken ct);
    Task<TeamDetail?> ReadTeamAsync(Guid id, CancellationToken ct);
    Task<FieldOptions> OptionsAsync(CancellationToken ct);
    Task<IDbContextTransaction> BeginWriteAsync(CancellationToken ct);
    Task<Team?> FindTeamAsync(Guid id, CancellationToken ct);
    Task<User?> FindMemberAsync(Guid id, bool supervisor, CancellationToken ct);
    Task<bool> IsActiveSupervisorAsync(Guid id, CancellationToken ct);
    Task<int> CountZonesAsync(Guid[] ids, Guid? teamId, CancellationToken ct);
    Task SetTeamZonesAsync(Guid id, Guid[] zoneIds, CancellationToken ct);
    Task SetVisitorZonesAsync(Guid id, Guid[] zoneIds, CancellationToken ct);
    Task RemoveOutOfScopeVisitorZonesAsync(Guid teamId, CancellationToken ct);
    Task ClearInvalidCustomerAssignmentsAsync(CancellationToken ct);
    Task<Customer?> FindCustomerAsync(Guid id, CancellationToken ct);
    Task<List<FieldOption>> EligibleVisitorsAsync(Guid? zoneId, CancellationToken ct);
    Task<bool> IsEligibleVisitorAsync(Guid id, Guid? zoneId, CancellationToken ct);
    void AddTeam(Team team);
    void AddAudit(SecurityAudit audit);
    Task SaveAsync(CancellationToken ct);
}
