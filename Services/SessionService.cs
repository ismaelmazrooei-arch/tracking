using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Services;

public sealed class SessionService(AppDbContext database, IConfiguration configuration)
{
    private const string StampClaim = "security_stamp";
    private const string SessionClaim = "session_id";

    public SessionTokens Start(User user, DateTime now)
    {
        var session = new AuthSession
        {
            UserId = user.Id, SecurityStamp = user.SecurityStamp, ExpiresAt = now.AddDays(7)
        };
        database.AuthSessions.Add(session);
        return Issue(user, session, now);
    }

    public SessionTokens CreateLegacyToken(User user, DateTime now) =>
        new(CreateAccessToken(user, null, now, now.AddDays(1)), now.AddDays(1), string.Empty, now);

    public async Task<SessionTokens?> ExchangeAsync(string token, bool revoke, CancellationToken cancellationToken)
    {
        var hash = Hash(token);
        while (true)
        {
            var credential = await database.RefreshCredentials
                .Include(t => t.Session).ThenInclude(s => s.User)
                .SingleOrDefaultAsync(t => t.Hash == hash, cancellationToken);
            if (credential is null)
                return null;

            var session = credential.Session;
            var user = session.User;
            var now = DateTime.UtcNow;
            if (session.RevokedAt.HasValue || session.ExpiresAt <= now ||
                !user.IsActive || session.SecurityStamp != user.SecurityStamp)
                return null;

            SessionTokens? result = null;
            session.Revision = Guid.NewGuid();
            if (revoke || credential.UsedAt.HasValue)
            {
                session.RevokedAt = now;
                database.SecurityAudits.Add(new SecurityAudit
                {
                    ActorId = user.Id, TargetId = user.Id, Action = revoke ? "session.revoked" : "session.reuse"
                });
            }
            else
            {
                credential.UsedAt = now;
                result = Issue(user, session, now);
                database.SecurityAudits.Add(new SecurityAudit
                {
                    ActorId = user.Id, TargetId = user.Id, Action = "session.rotated"
                });
            }

            try
            {
                await database.SaveChangesAsync(cancellationToken);
                return result;
            }
            catch (DbUpdateConcurrencyException)
            {
                database.ChangeTracker.Clear();
            }
        }
    }

    public async Task<bool> IsCurrentAsync(ClaimsPrincipal? principal, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return false;

        var user = await database.Users.AsNoTracking().Where(u => u.Id == userId && u.IsActive)
            .Select(u => new { u.SecurityStamp, u.Role }).SingleOrDefaultAsync(cancellationToken);
        if (user is null || principal!.FindFirstValue(StampClaim) != user.SecurityStamp?.ToString() ||
            !principal.IsInRole(user.Role))
            return false;

        var session = principal.FindFirstValue(SessionClaim);
        if (session is null)
            return true;

        var now = DateTime.UtcNow;
        return Guid.TryParse(session, out var sessionId) &&
            await database.AuthSessions.AnyAsync(s => s.Id == sessionId && s.UserId == userId &&
                s.RevokedAt == null && s.ExpiresAt > now, cancellationToken);
    }

    private SessionTokens Issue(User user, AuthSession session, DateTime now)
    {
        var refresh = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        database.RefreshCredentials.Add(new RefreshCredential { Hash = Hash(refresh), SessionId = session.Id });
        var expiry = now.AddMinutes(15);
        if (expiry > session.ExpiresAt)
            expiry = session.ExpiresAt;
        return new(CreateAccessToken(user, session.Id, now, expiry), expiry, refresh, session.ExpiresAt);
    }

    private static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private string CreateAccessToken(User user, Guid? sessionId, DateTime now, DateTime expiry)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.Role, user.Role)
        };
        if (user.SecurityStamp.HasValue)
            claims.Add(new(StampClaim, user.SecurityStamp.Value.ToString()));
        if (sessionId.HasValue)
            claims.Add(new(SessionClaim, sessionId.Value.ToString()));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuration["Jwt:Key"]!));
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims), IssuedAt = now, NotBefore = now, Expires = expiry,
            Issuer = configuration["Jwt:Issuer"], Audience = configuration["Jwt:Audience"],
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256Signature)
        };
        var handler = new JwtSecurityTokenHandler();
        return handler.WriteToken(handler.CreateToken(descriptor));
    }
}
