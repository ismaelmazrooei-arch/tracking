using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Infrastructure;
using VisitorTracking.Api.Repositories;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Route(ApiResponse.RoutePrefix + "/settings")]
[Authorize(Policy = Permissions.SettingsManage)]
[ResponseCache(NoStore = true)]
public sealed class SettingsController(SettingsService settings, FieldVisibility visibility) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Read(CancellationToken ct) => Ok(await settings.ReadAsync(ct));

    [HttpPut]
    public async Task<IActionResult> Update(UpdateSettingsRequest request, CancellationToken ct)
    {
        var updated = await settings.UpdateAsync(visibility.Current.ActorId, request, ct);
        return updated is null
            ? Conflict(new ProblemDetails { Title = "Settings changed. Reload them before saving." })
            : Ok(updated);
    }
}
