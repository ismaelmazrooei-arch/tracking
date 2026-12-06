using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.DTOs;

public sealed record SessionTokens(string Token, DateTime ExpiresAt, string RefreshToken, DateTime RefreshExpiresAt);

public sealed record RefreshRequest([StringLength(128)] string? RefreshToken);

public sealed record ChangePasswordRequest(
    [Required, StringLength(100)] string CurrentPassword,
    [Required, StringLength(100, MinimumLength = 12)] string NewPassword);

public sealed record ResetPasswordRequest([Required, StringLength(100, MinimumLength = 12)] string NewPassword);
public sealed record UpdateUserRequest([Required, StringLength(32)] string Role, [Required] bool? IsActive);
public sealed record SetPermissionRequest([Required] bool? Allowed);
public sealed record UserSummary(Guid Id, string Username, string FullName, string Role, bool IsActive);
public sealed record CurrentUser(UserSummary User, IReadOnlyList<string> Permissions);
public sealed record SecurityAuditSummary(Guid? ActorId, Guid? TargetId, string Action, string? Detail, DateTime OccurredAt);
public sealed record SecurityPage<T>(IReadOnlyList<T> Items, int TotalCount, int PageNumber, int PageSize)
{
    public int TotalPages => (int)Math.Ceiling((double)TotalCount / PageSize);
}
