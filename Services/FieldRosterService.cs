using Microsoft.EntityFrameworkCore;
using Npgsql;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public sealed class FieldRosterService(IFieldRosterRepository repository)
{
    public Task<SecurityPage<FieldMember>> MembersAsync(bool supervisors, FieldRosterSearch filters, CancellationToken ct) =>
        repository.ListMembersAsync(supervisors, filters, ct);
    public Task<FieldMember?> MemberAsync(Guid id, bool supervisor, CancellationToken ct) =>
        repository.ReadMemberAsync(id, supervisor, ct);
    public Task<SecurityPage<TeamDetail>> TeamsAsync(FieldRosterSearch filters, CancellationToken ct) =>
        repository.ListTeamsAsync(filters, ct);
    public Task<TeamDetail?> TeamAsync(Guid id, CancellationToken ct) => repository.ReadTeamAsync(id, ct);
    public Task<FieldOptions> OptionsAsync(CancellationToken ct) => repository.OptionsAsync(ct);

    public async Task<RosterResult> SaveTeamAsync(Guid? id, TeamInput input, CancellationToken ct)
    {
        if (repository.Scope.IsRestricted) return Forbidden();
        if (string.IsNullOrWhiteSpace(input.Name) || input.IsActive is null)
            return Invalid("A team name and status are required.");
        await using var tx = await repository.BeginWriteAsync(ct);
        var team = id.HasValue ? await repository.FindTeamAsync(id.Value, ct) : new Team();
        if (team is null) return Missing();
        if (input.SupervisorId is { } supervisor && supervisor != team.SupervisorId &&
            !await repository.IsActiveSupervisorAsync(supervisor, ct))
            return Invalid("Choose an active supervisor account.");

        var lostActivity = team.IsActive && input.IsActive is false;
        team.Code = input.Code.ToUpperInvariant();
        team.Name = input.Name.Trim();
        team.IsActive = input.IsActive.Value;
        team.SupervisorId = input.SupervisorId;
        if (!id.HasValue) repository.AddTeam(team);
        Audit(team.Id, id.HasValue ? "team.updated" : "team.created");
        if (await SaveAsync(ct) is { } conflict) return conflict;
        if (lostActivity) await repository.ClearInvalidCustomerAssignmentsAsync(ct);
        var detail = await repository.ReadTeamAsync(team.Id, ct);
        await tx.CommitAsync(ct);
        return Success(detail);
    }

    public async Task<RosterResult> SaveMemberAsync(Guid id, bool supervisor, FieldMemberInput input, CancellationToken ct)
    {
        if (repository.Scope.IsRestricted) return Forbidden();
        if (string.IsNullOrWhiteSpace(input.FullName) || input.IsActive is null || (supervisor && input.TeamId.HasValue))
            return Invalid("Specify a name and account status. Assign a supervisor from the team editor.");
        await using var tx = await repository.BeginWriteAsync(ct);
        var member = await repository.FindMemberAsync(id, supervisor, ct);
        if (member is null) return Missing();

        var moved = member.TeamId != input.TeamId;
        if (moved && input.TeamId is { } teamId &&
            await repository.FindTeamAsync(teamId, ct) is not { IsActive: true })
            return Invalid("Choose an active team.");

        var lostActivity = member.IsActive && input.IsActive is false;
        if (member.IsActive != input.IsActive.Value) member.SecurityStamp = Guid.NewGuid();
        member.IsActive = input.IsActive.Value;
        member.Revision = Guid.NewGuid();
        member.FullName = input.FullName.Trim();
        member.PhoneNumber = input.PhoneNumber?.Trim() ?? "";
        member.TeamId = input.TeamId;
        if (moved) await repository.SetVisitorZonesAsync(id, [], ct);
        Audit(id, supervisor ? "supervisor.updated" : "visitor.updated");
        if (await SaveAsync(ct) is { } conflict) return conflict;
        if (!supervisor && (moved || lostActivity)) await repository.ClearInvalidCustomerAssignmentsAsync(ct);
        var detail = await repository.ReadMemberAsync(id, supervisor, ct);
        await tx.CommitAsync(ct);
        return Success(detail);
    }

    public async Task<RosterResult> AssignTeamZonesAsync(Guid id, Guid[] zoneIds, CancellationToken ct)
    {
        if (repository.Scope.IsRestricted) return Forbidden();
        await using var tx = await repository.BeginWriteAsync(ct);
        if (await repository.FindTeamAsync(id, ct) is null) return Missing();
        zoneIds = zoneIds.Distinct().ToArray();
        if (await repository.CountZonesAsync(zoneIds, null, ct) != zoneIds.Length)
            return Invalid("One or more zones do not exist.");

        await repository.SetTeamZonesAsync(id, zoneIds, ct);
        Audit(id, "team.zones_updated");
        if (await SaveAsync(ct) is { } conflict) return conflict;
        await repository.RemoveOutOfScopeVisitorZonesAsync(id, ct);
        await repository.ClearInvalidCustomerAssignmentsAsync(ct);
        await tx.CommitAsync(ct);
        return Success();
    }

    public async Task<RosterResult> AssignVisitorZonesAsync(Guid id, Guid[] zoneIds, CancellationToken ct)
    {
        if (repository.Scope.IsRestricted) return Forbidden();
        await using var tx = await repository.BeginWriteAsync(ct);
        var visitor = await repository.FindMemberAsync(id, false, ct);
        if (visitor is null) return Missing();
        zoneIds = zoneIds.Distinct().ToArray();
        if (zoneIds.Length > 0 && (visitor.TeamId is null ||
            await repository.CountZonesAsync(zoneIds, visitor.TeamId, ct) != zoneIds.Length))
            return Invalid("Assign only zones that belong to the visitor's team.");

        await repository.SetVisitorZonesAsync(id, zoneIds, ct);
        Audit(id, "visitor.zones_updated");
        if (await SaveAsync(ct) is { } conflict) return conflict;
        await repository.ClearInvalidCustomerAssignmentsAsync(ct);
        await tx.CommitAsync(ct);
        return Success();
    }

    public async Task<RosterResult> CustomerAssignmentAsync(Guid id, CancellationToken ct)
    {
        if (repository.Scope.Role == "Visitor") return Forbidden();
        var customer = await repository.FindCustomerAsync(id, ct);
        if (customer is null) return Missing();
        var eligible = customer.IsActive ? await repository.EligibleVisitorsAsync(customer.ZoneId, ct) : [];
        return Success(new CustomerVisitorAssignment(customer.AssignedVisitorId, eligible));
    }

    public async Task<RosterResult> AssignCustomerAsync(Guid id, Guid? visitorId, CancellationToken ct)
    {
        if (repository.Scope.Role == "Visitor") return Forbidden();
        await using var tx = await repository.BeginWriteAsync(ct);
        var customer = await repository.FindCustomerAsync(id, ct);
        if (customer is null) return Missing();
        if (visitorId.HasValue && (!customer.IsActive ||
            !await repository.IsEligibleVisitorAsync(visitorId.Value, customer.ZoneId, ct)))
            return Invalid("Choose an active visitor from an authorized team who serves the customer's zone.");

        customer.AssignedVisitorId = visitorId;
        Audit(id, "customer.visitor_updated", visitorId?.ToString());
        if (await SaveAsync(ct) is { } conflict) return conflict;
        await tx.CommitAsync(ct);
        return Success();
    }

    private void Audit(Guid target, string action, string? detail = null) =>
        repository.AddAudit(new SecurityAudit { ActorId = repository.Scope.ActorId, TargetId = target, Action = action, Detail = detail });

    private async Task<RosterResult?> SaveAsync(CancellationToken ct)
    {
        try
        {
            await repository.SaveAsync(ct);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(RosterStatus.Conflict, "The account or assignment was changed by another request.");
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return new(RosterStatus.Conflict, "The team code or assignment already exists.");
        }
    }

    private static RosterResult Success(object? data = null) => new(RosterStatus.Success, Data: data);
    private static RosterResult Invalid(string message) => new(RosterStatus.Invalid, message);
    private static RosterResult Missing() => new(RosterStatus.Missing, "The requested record is unavailable.");
    private static RosterResult Forbidden() => new(RosterStatus.Forbidden, "The requested operation requires broader access.");
}

public enum RosterStatus { Success, Invalid, Missing, Forbidden, Conflict }
public sealed record RosterResult(RosterStatus Status, string? Message = null, object? Data = null);
