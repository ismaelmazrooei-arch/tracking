using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public sealed class SecurityAdministrationService(AppDbContext database, IFieldRosterRepository roster)
{
    public static Guid Subject(ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public async Task<CurrentUser?> GetCurrentAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await database.Users.AsNoTracking().Where(u => u.Id == id && u.IsActive)
            .Select(u => new UserSummary(u.Id, u.Username, u.FullName, u.Role, u.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null)
            return null;

        return new(user, await GetPermissionsAsync(user.Role, cancellationToken));
    }

    public async Task<string[]> GetPermissionsAsync(string role, CancellationToken cancellationToken)
    {
        var overrides = await database.RolePermissions.AsNoTracking().Where(p => p.Role == role)
            .ToDictionaryAsync(p => p.Permission, p => p.Allowed, cancellationToken);
        return Permissions.All.Where(permission => overrides.GetValueOrDefault(permission,
            Permissions.IsAllowedByDefault(role, permission))).ToArray();
    }

    public async Task<SecurityPage<UserSummary>> ListUsersAsync(
        int page, int pageSize, string? search, CancellationToken cancellationToken)
    {
        var query = database.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(user => user.Username.Contains(search) || user.FullName.Contains(search));
        var total = await query.CountAsync(cancellationToken);
        var users = await query.OrderBy(u => u.Username).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(u => new UserSummary(u.Id, u.Username, u.FullName, u.Role, u.IsActive)).ToListAsync(cancellationToken);
        return new(users, total, page, pageSize);
    }

    public async Task<SecurityPage<SecurityAuditSummary>> ListAuditAsync(
        int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = database.SecurityAudits.AsNoTracking();
        var total = await query.CountAsync(cancellationToken);
        var events = await query.OrderByDescending(e => e.OccurredAt).ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => new SecurityAuditSummary(e.ActorId, e.TargetId, e.Action, e.Detail, e.OccurredAt))
            .ToListAsync(cancellationToken);
        return new(events, total, page, pageSize);
    }

    public async Task<AccountResult> UpdateUserAsync(
        Guid actor, Guid id, UpdateUserRequest request, CancellationToken cancellationToken)
    {
        if (!Permissions.Roles.Contains(request.Role) || !request.IsActive.HasValue)
            return AccountResult.Invalid;
        await using var tx = database.Database.IsRelational() ? await roster.BeginWriteAsync(cancellationToken) : null;
        var user = await database.Users.FindAsync([id], cancellationToken);
        if (user is null)
            return AccountResult.Missing;
        if (id == actor || Permissions.IsAdministrator(user.Role) || Permissions.IsAdministrator(request.Role))
            return AccountResult.Forbidden;
        if (user.Role == request.Role && user.IsActive == request.IsActive)
            return AccountResult.Success;
        if (user.Role != request.Role && (user.TeamId.HasValue ||
            await database.Teams.AnyAsync(t => t.SupervisorId == id, cancellationToken)))
            return AccountResult.Conflict;

        var becameInactiveVisitor = user.Role == "Visitor" && user.IsActive && !request.IsActive.Value;
        user.Role = request.Role;
        user.IsActive = request.IsActive.Value;
        var result = await SaveAccountChangeAsync(user, actor, "account.updated", request.Role, cancellationToken);
        if (result == AccountResult.Success && tx is not null)
        {
            if (becameInactiveVisitor) await roster.ClearInvalidCustomerAssignmentsAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        return result;
    }

    public async Task<AccountResult> SetPasswordAsync(
        Guid actor, Guid id, string newPassword, string? currentPassword, CancellationToken cancellationToken)
    {
        if (Encoding.UTF8.GetByteCount(newPassword) > 72)
            return AccountResult.Invalid;
        var user = await database.Users.FindAsync([id], cancellationToken);
        if (user is null)
            return AccountResult.Missing;

        if (currentPassword is null)
        {
            if (id == actor || Permissions.IsAdministrator(user.Role))
                return AccountResult.Forbidden;
        }
        else if (!user.IsActive || !BCrypt.Net.BCrypt.Verify(currentPassword, user.PasswordHash))
        {
            return AccountResult.Invalid;
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        user.FailedLogins = 0;
        user.LockedUntil = null;
        return await SaveAccountChangeAsync(user, actor,
            currentPassword is null ? "password.reset" : "password.changed", null, cancellationToken);
    }

    public async Task<AccountResult> SetPermissionAsync(
        Guid actor, string role, string permission, bool allowed, CancellationToken cancellationToken)
    {
        if (!Permissions.Roles.Contains(role) || !Permissions.Operational.Contains(permission))
            return AccountResult.Invalid;
        if (Permissions.IsAdministrator(role))
            return AccountResult.Forbidden;
        if (permission == Permissions.TrackingSubmit && role != "Visitor")
            return AccountResult.Forbidden;

        var grant = await database.RolePermissions.FindAsync([role, permission], cancellationToken);
        if (grant is null)
            database.RolePermissions.Add(new RolePermission { Role = role, Permission = permission, Allowed = allowed });
        else
            grant.Allowed = allowed;

        database.SecurityAudits.Add(new SecurityAudit
        {
            ActorId = actor, Action = allowed ? "permission.granted" : "permission.denied", Detail = $"{role}/{permission}"
        });
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return AccountResult.Success;
        }
        catch (DbUpdateException exception) when
            (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return AccountResult.Conflict;
        }
    }

    private async Task<AccountResult> SaveAccountChangeAsync(
        User user, Guid actor, string action, string? detail, CancellationToken cancellationToken)
    {
        user.SecurityStamp = Guid.NewGuid();
        user.Revision = Guid.NewGuid();
        database.SecurityAudits.Add(new SecurityAudit { ActorId = actor, TargetId = user.Id, Action = action, Detail = detail });
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return AccountResult.Success;
        }
        catch (DbUpdateConcurrencyException)
        {
            return AccountResult.Conflict;
        }
    }
}

public enum AccountResult
{
    Success, Missing, Forbidden, Invalid, Conflict
}
