using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Infrastructure;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Route(ApiResponse.RoutePrefix)]
[ResponseCache(NoStore = true)]
public sealed class SecurityAdministrationController(SecurityAdministrationService security) : ControllerBase
{
    [Authorize(Policy = Permissions.UsersManage)]
    [HttpGet("users")]
    public async Task<IActionResult> ListUsers(
        CancellationToken cancellationToken, [FromQuery, Range(1, 100000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20, [FromQuery, StringLength(100)] string? search = null) =>
        Ok(await security.ListUsersAsync(page, pageSize, search, cancellationToken));

    [Authorize(Policy = Permissions.UsersManage)]
    [HttpPut("users/{id:guid}")]
    public async Task<IActionResult> UpdateUser(Guid id, UpdateUserRequest request, CancellationToken cancellationToken) =>
        ToResponse(await security.UpdateUserAsync(SecurityAdministrationService.Subject(User), id, request, cancellationToken));

    [Authorize(Policy = Permissions.UsersManage)]
    [HttpPost("users/{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, ResetPasswordRequest request, CancellationToken cancellationToken) =>
        ToResponse(await security.SetPasswordAsync(
            SecurityAdministrationService.Subject(User), id, request.NewPassword, null, cancellationToken));

    [Authorize(Policy = Permissions.RolesManage)]
    [HttpGet("roles")]
    public async Task<IActionResult> ListRoles(CancellationToken cancellationToken)
    {
        var roles = new List<object>();
        foreach (var role in Permissions.Roles)
            roles.Add(new { Role = role, Permissions = await security.GetPermissionsAsync(role, cancellationToken) });
        return Ok(roles);
    }

    [Authorize(Policy = Permissions.PermissionsManage)]
    [HttpGet("permissions")]
    public IActionResult ListPermissions() => Ok(Permissions.All);

    [Authorize(Policy = Permissions.UsersManage)]
    [HttpGet("audit-logs")]
    public async Task<IActionResult> ListAudit(
        CancellationToken cancellationToken, [FromQuery, Range(1, 100000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20) =>
        Ok(await security.ListAuditAsync(page, pageSize, cancellationToken));

    [Authorize(Policy = Permissions.PermissionsManage)]
    [HttpPut("roles/{role}/permissions/{permission}")]
    public async Task<IActionResult> SetPermission(
        string role, string permission, SetPermissionRequest request, CancellationToken cancellationToken) =>
        ToResponse(await security.SetPermissionAsync(
            SecurityAdministrationService.Subject(User), role, permission, request.Allowed!.Value, cancellationToken));

    private IActionResult ToResponse(AccountResult result) => result switch
    {
        AccountResult.Success => NoContent(),
        AccountResult.Missing => NotFound(),
        AccountResult.Forbidden => StatusCode(StatusCodes.Status403Forbidden),
        AccountResult.Conflict => Conflict(),
        _ => BadRequest()
    };
}
