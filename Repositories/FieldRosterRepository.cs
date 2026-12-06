using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public sealed class FieldRosterRepository(AppDbContext database, FieldVisibility visibility) : IFieldRosterRepository
{
    public FieldScope Scope => visibility.Current;

    public async Task<SecurityPage<FieldMember>> ListMembersAsync(
        bool supervisors, FieldRosterSearch filters, CancellationToken ct)
    {
        var users = Members(supervisors).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filters.Search))
        {
            var search = filters.Search.Trim();
            users = users.Where(u => u.Username.Contains(search) || u.FullName.Contains(search));
        }
        if (filters.Active.HasValue)
            users = users.Where(u => u.IsActive == filters.Active);
        if (filters.TeamId.HasValue)
            users = supervisors
                ? users.Where(u => database.Teams.Any(t => t.Id == filters.TeamId && t.SupervisorId == u.Id))
                : users.Where(u => u.TeamId == filters.TeamId);

        var total = await users.CountAsync(ct);
        var ordered = users.OrderBy(u => u.FullName).ThenBy(u => u.Username);
        var items = await ProjectMembers(ordered.Skip((filters.Page - 1) * filters.PageSize).Take(filters.PageSize), supervisors)
            .ToListAsync(ct);
        return new(items, total, filters.Page, filters.PageSize);
    }

    public Task<FieldMember?> ReadMemberAsync(Guid id, bool supervisor, CancellationToken ct) =>
        ProjectMembers(Members(supervisor).AsNoTracking().Where(u => u.Id == id), supervisor).SingleOrDefaultAsync(ct);

    public async Task<SecurityPage<TeamDetail>> ListTeamsAsync(FieldRosterSearch filters, CancellationToken ct)
    {
        var teams = visibility.Teams(Scope).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filters.Search))
        {
            var search = filters.Search.Trim();
            teams = teams.Where(t => t.Name.Contains(search) || t.Code.Contains(search.ToUpperInvariant()));
        }
        if (filters.Active.HasValue)
            teams = teams.Where(t => t.IsActive == filters.Active);
        if (filters.TeamId.HasValue)
            teams = teams.Where(t => t.Id == filters.TeamId);

        var total = await teams.CountAsync(ct);
        var items = await ProjectTeams(teams.OrderBy(t => t.Code).Skip((filters.Page - 1) * filters.PageSize)
            .Take(filters.PageSize)).ToListAsync(ct);
        return new(items, total, filters.Page, filters.PageSize);
    }

    public Task<TeamDetail?> ReadTeamAsync(Guid id, CancellationToken ct) =>
        ProjectTeams(visibility.Teams(Scope).AsNoTracking().Where(t => t.Id == id)).SingleOrDefaultAsync(ct);

    public async Task<FieldOptions> OptionsAsync(CancellationToken ct)
    {
        var scope = Scope;
        var teams = await visibility.Teams(scope).OrderBy(t => t.Code).Select(t => new FieldOption(t.Id, t.Name)).ToListAsync(ct);
        var supervisors = await visibility.Supervisors(scope).Where(u => u.IsActive).OrderBy(u => u.FullName).ThenBy(u => u.Username)
            .Select(u => new FieldOption(u.Id, u.FullName == "" ? u.Username : u.FullName)).ToListAsync(ct);
        var zones = await visibility.Zones(database.Zones.AsNoTracking(), scope).OrderBy(z => z.Code)
            .Select(z => new FieldOption(z.Id, z.Name)).ToListAsync(ct);
        return new(teams, supervisors, zones);
    }

    public async Task<IDbContextTransaction> BeginWriteAsync(CancellationToken ct)
    {
        var transaction = await database.Database.BeginTransactionAsync(ct);
        try
        {
            // Share the lock order of zone edits and customer location writes.
            await database.Database.ExecuteSqlRawAsync("""LOCK TABLE "Zones", "Customers" IN SHARE ROW EXCLUSIVE MODE""", ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public Task<Team?> FindTeamAsync(Guid id, CancellationToken ct) =>
        database.Teams.SingleOrDefaultAsync(t => t.Id == id, ct);

    public Task<User?> FindMemberAsync(Guid id, bool supervisor, CancellationToken ct) =>
        Members(supervisor).SingleOrDefaultAsync(u => u.Id == id, ct);

    public Task<bool> IsActiveSupervisorAsync(Guid id, CancellationToken ct) =>
        database.Users.AnyAsync(u => u.Id == id && u.Role == "Supervisor" && u.IsActive, ct);

    public Task<int> CountZonesAsync(Guid[] ids, Guid? teamId, CancellationToken ct) =>
        teamId.HasValue
            ? database.TeamZones.CountAsync(a => a.TeamId == teamId && ids.Contains(a.ZoneId), ct)
            : database.Zones.CountAsync(z => ids.Contains(z.Id), ct);

    public async Task SetTeamZonesAsync(Guid id, Guid[] zoneIds, CancellationToken ct)
    {
        var previous = await database.TeamZones.Where(a => a.TeamId == id).ToListAsync(ct);
        database.TeamZones.RemoveRange(previous.Where(a => !zoneIds.Contains(a.ZoneId)));
        database.TeamZones.AddRange(zoneIds.Except(previous.Select(a => a.ZoneId))
            .Select(zoneId => new TeamZoneAssignment { TeamId = id, ZoneId = zoneId }));
    }

    public async Task SetVisitorZonesAsync(Guid id, Guid[] zoneIds, CancellationToken ct)
    {
        var previous = await database.VisitorZones.Where(a => a.VisitorId == id).ToListAsync(ct);
        database.VisitorZones.RemoveRange(previous.Where(a => !zoneIds.Contains(a.ZoneId)));
        database.VisitorZones.AddRange(zoneIds.Except(previous.Select(a => a.ZoneId))
            .Select(zoneId => new VisitorZoneAssignment { VisitorId = id, ZoneId = zoneId }));
    }

    public Task RemoveOutOfScopeVisitorZonesAsync(Guid teamId, CancellationToken ct) =>
        database.VisitorZones.Where(a => a.Visitor.TeamId == teamId && !database.TeamZones.Any(t =>
            t.TeamId == teamId && t.ZoneId == a.ZoneId)).ExecuteDeleteAsync(ct);

    public Task ClearInvalidCustomerAssignmentsAsync(CancellationToken ct) =>
        database.Customers.Where(c => c.AssignedVisitorId != null &&
                (!c.IsActive || !AppDbContext.VisitorCanServeZone(c.AssignedVisitorId, c.ZoneId)))
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.AssignedVisitorId, (Guid?)null), ct);

    public Task<Customer?> FindCustomerAsync(Guid id, CancellationToken ct) =>
        visibility.Customers(database.Customers, Scope).SingleOrDefaultAsync(c => c.Id == id, ct);

    public Task<List<FieldOption>> EligibleVisitorsAsync(Guid? zoneId, CancellationToken ct) => Eligible(zoneId)
        .OrderBy(u => u.FullName).ThenBy(u => u.Username)
        .Select(u => new FieldOption(u.Id, u.FullName == "" ? u.Username : u.FullName)).ToListAsync(ct);

    public Task<bool> IsEligibleVisitorAsync(Guid id, Guid? zoneId, CancellationToken ct) =>
        Eligible(zoneId).AnyAsync(u => u.Id == id, ct);

    public void AddTeam(Team team) => database.Teams.Add(team);
    public void AddAudit(SecurityAudit audit) => database.SecurityAudits.Add(audit);
    public Task SaveAsync(CancellationToken ct) => database.SaveChangesAsync(ct);

    private IQueryable<User> Eligible(Guid? zoneId) =>
        visibility.Visitors(Scope).Where(u => AppDbContext.VisitorCanServeZone(u.Id, zoneId));

    private IQueryable<User> Members(bool supervisors) =>
        supervisors ? visibility.Supervisors(Scope) : visibility.Visitors(Scope);

    private IQueryable<FieldMember> ProjectMembers(IQueryable<User> query, bool supervisor) =>
        query.Select(u => new FieldMember(u.Id, u.Username, u.FullName, u.PhoneNumber, u.IsActive, u.TeamId,
            u.Team == null ? null : u.Team.Name,
            supervisor
                ? database.Zones.Where(z => z.IsActive && database.TeamZones.Any(a =>
                        a.ZoneId == z.Id && a.Team.IsActive && a.Team.SupervisorId == u.Id))
                    .OrderBy(z => z.Id).Select(z => z.Id).ToArray()
                : database.VisitorZones.Where(a => a.VisitorId == u.Id).OrderBy(a => a.ZoneId).Select(a => a.ZoneId).ToArray()));

    private IQueryable<TeamDetail> ProjectTeams(IQueryable<Team> query) =>
        query.Select(t => new TeamDetail(t.Id, t.Code, t.Name, t.IsActive, t.SupervisorId,
            t.Supervisor == null ? null : t.Supervisor.FullName == "" ? t.Supervisor.Username : t.Supervisor.FullName,
            database.Users.Count(u => u.TeamId == t.Id && u.Role == "Visitor"),
            database.TeamZones.Where(a => a.TeamId == t.Id).OrderBy(a => a.ZoneId).Select(a => a.ZoneId).ToArray()));
}
