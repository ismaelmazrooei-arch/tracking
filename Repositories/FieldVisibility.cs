using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public sealed class FieldVisibility(AppDbContext database, IHttpContextAccessor http)
{
    public FieldScope Current => FieldScope.FromPrincipal(http.HttpContext?.User);

    public IQueryable<Team> Teams(FieldScope scope)
    {
        var teams = database.Teams.AsQueryable();
        return scope.Role switch
        {
            "Supervisor" => teams.Where(t => t.IsActive && t.SupervisorId == scope.ActorId),
            "Visitor" => teams.Where(t => t.IsActive && database.Users.Any(u =>
                u.Id == scope.ActorId && u.TeamId == t.Id && u.IsActive && u.Role == "Visitor")),
            _ => teams
        };
    }

    public IQueryable<Guid> ZoneIds(FieldScope scope)
    {
        var teams = Teams(scope).Select(t => t.Id);
        var zones = database.TeamZones.Where(a => teams.Contains(a.TeamId) && a.Zone.IsActive).Select(a => a.ZoneId);
        return scope.Role == "Visitor"
            ? zones.Where(id => database.VisitorZones.Any(a => a.VisitorId == scope.ActorId && a.ZoneId == id))
            : zones;
    }

    public IQueryable<Zone> Zones(IQueryable<Zone> query, FieldScope scope)
    {
        var ids = ZoneIds(scope);
        return scope.IsRestricted ? query.Where(z => ids.Contains(z.Id)) : query;
    }

    public IQueryable<Customer> Customers(IQueryable<Customer> query, FieldScope scope)
    {
        if (!scope.IsRestricted)
            return query;

        var zones = ZoneIds(scope);
        query = query.Where(c => c.ZoneId.HasValue && zones.Contains(c.ZoneId.Value));
        if (scope.Role == "Visitor")
            return query.Where(c => c.IsActive && c.AssignedVisitorId == scope.ActorId);

        var visitors = Visitors(scope);
        return query.Where(c => c.AssignedVisitorId == null || visitors.Any(u => u.Id == c.AssignedVisitorId));
    }

    public IQueryable<User> Visitors(FieldScope scope)
    {
        var visitors = database.Users.Where(u => u.Role == "Visitor");
        var teams = Teams(scope).Select(t => t.Id);
        return scope.Role switch
        {
            "Supervisor" => visitors.Where(u => u.TeamId.HasValue && teams.Contains(u.TeamId.Value)),
            "Visitor" => visitors.Where(u => u.Id == scope.ActorId),
            _ => visitors
        };
    }

    public IQueryable<User> Supervisors(FieldScope scope)
    {
        var supervisors = database.Users.Where(u => u.Role == "Supervisor");
        var teams = Teams(scope);
        return scope.Role switch
        {
            "Supervisor" => supervisors.Where(u => u.Id == scope.ActorId),
            "Visitor" => supervisors.Where(u => teams.Any(t => t.SupervisorId == u.Id)),
            _ => supervisors
        };
    }
}

public readonly record struct FieldScope(Guid ActorId, string? Role)
{
    public bool IsRestricted => Role is "Supervisor" or "Visitor";

    public static FieldScope FromPrincipal(ClaimsPrincipal? principal) => new(
        Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty,
        principal?.FindFirstValue(ClaimTypes.Role));
}
