using Microsoft.EntityFrameworkCore;
using Npgsql;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Services;

public class AuthService : IAuthService
{
    private readonly AppDbContext _context;
    private readonly SessionService _sessions;

    public AuthService(AppDbContext context, SessionService sessions)
    {
        _context = context;
        _sessions = sessions;
    }

    public async Task<User?> RegisterAsync(RegisterDto request) => await CreateUserAsync(request, "Visitor");

    public Task<User?> RegisterStaffAsync(StaffRegisterDto request, Guid? actor = null) =>
        CreateUserAsync(request, request.Role, actor);

    private async Task<User?> CreateUserAsync(RegisterDto request, string role, Guid? actor = null)
    {
        // بررسی تکراری نبودن نام کاربری
        if (await _context.Users.AnyAsync(u => u.Username == request.Username))
            return null; 

        var user = new User
        {
            Username = request.Username,
            FullName = request.FullName,
            PhoneNumber = request.PhoneNumber,
            Role = role,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password) // هش کردن پسورد
        };

        _context.Users.Add(user);
        _context.SecurityAudits.Add(new SecurityAudit { ActorId = actor, TargetId = user.Id, Action = "account.created", Detail = role });
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when
            (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return null;
        }
        return user;
    }

    public Task<string?> LoginAsync(LoginDto request) => LoginLegacyAsync(request);

    private async Task<string?> LoginLegacyAsync(LoginDto request)
    {
        var result = await AuthenticateAsync(request, false, CancellationToken.None);
        return result?.Token;
    }

    public Task<SessionTokens?> LoginSessionAsync(LoginDto request, CancellationToken cancellationToken) =>
        AuthenticateAsync(request, true, cancellationToken);

    private async Task<SessionTokens?> AuthenticateAsync(LoginDto request, bool createSession, CancellationToken cancellationToken)
    {
        while (true)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == request.Username, cancellationToken);
            var now = DateTime.UtcNow;
            var correctPassword = BCrypt.Net.BCrypt.Verify(request.Password, user?.PasswordHash ?? UnknownUserHash);
            if (user is null || !user.IsActive || user.LockedUntil > now)
                return null;

            if (user.LockedUntil.HasValue)
                user.FailedLogins = 0;
            user.LockedUntil = null;
            user.Revision = Guid.NewGuid();

            SessionTokens? result = null;
            if (correctPassword)
            {
                user.FailedLogins = 0;
                result = createSession ? _sessions.Start(user, now) : _sessions.CreateLegacyToken(user, now);
            }
            else if (++user.FailedLogins >= 5)
            {
                user.LockedUntil = now.AddMinutes(15);
            }

            _context.SecurityAudits.Add(new SecurityAudit
            {
                ActorId = correctPassword ? user.Id : null,
                TargetId = user.Id,
                Action = correctPassword ? "login.succeeded" : user.LockedUntil.HasValue ? "account.locked" : "login.failed"
            });
            try
            {
                await _context.SaveChangesAsync(cancellationToken);
                return result;
            }
            catch (DbUpdateConcurrencyException)
            {
                _context.ChangeTracker.Clear();
            }
        }
    }

    private static readonly string UnknownUserHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString());
}
