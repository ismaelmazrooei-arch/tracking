using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Infrastructure;
using VisitorTracking.Api.Repositories;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Route(ApiResponse.RoutePrefix)]
[ResponseCache(NoStore = true)]
public sealed class TrackingController(TrackingService tracking, ShiftScheduleService schedules) : ControllerBase
{
    [Authorize(Policy = Permissions.ShiftsSelf)]
    [HttpPost("shifts/start")]
    public async Task<IActionResult> Start(CancellationToken ct) =>
        AsResponse(await tracking.SetShiftAsync(FieldScope.FromPrincipal(User), true, ct));

    [Authorize(Policy = Permissions.ShiftsSelf)]
    [HttpPost("shifts/end")]
    public async Task<IActionResult> End(CancellationToken ct) =>
        AsResponse(await tracking.SetShiftAsync(FieldScope.FromPrincipal(User), false, ct));

    [Authorize(Policy = Permissions.ShiftsView)]
    [HttpGet("shifts")]
    public async Task<IActionResult> Shifts(CancellationToken ct, [FromQuery] Guid? visitorId = null, [FromQuery] bool? active = null,
        [FromQuery, Range(1, 100000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20) =>
        Ok(await tracking.ShiftsAsync(FieldScope.FromPrincipal(User), visitorId, active, page, pageSize, ct));

    [Authorize(Policy = Permissions.TrackingSubmit)]
    [HttpPost("tracking/locations")]
    public async Task<IActionResult> Locations(LocationInput input, CancellationToken ct) =>
        AsResponse(await tracking.SubmitAsync(FieldScope.FromPrincipal(User), input, ct));

    [Authorize(Policy = Permissions.TrackingView)]
    [HttpGet("tracking/locations")]
    public async Task<IActionResult> Snapshot(CancellationToken ct) =>
        Ok(await tracking.SnapshotAsync(FieldScope.FromPrincipal(User), ct));

    [Authorize(Policy = Permissions.TrackingHistory)]
    [HttpGet("shifts/{id:guid}/locations")]
    public async Task<IActionResult> History(Guid id, CancellationToken ct) =>
        await tracking.HistoryAsync(FieldScope.FromPrincipal(User), id, ct) is { } history ? Ok(history) : NotFound();

    [Authorize(Policy = Permissions.ShiftsView)]
    [HttpGet("shift-schedules")]
    public async Task<IActionResult> Schedules(CancellationToken ct, [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null, [FromQuery, Range(1, 100000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20)
    {
        var start = from?.UtcDateTime ?? DateTime.UtcNow.Date;
        var end = to?.UtcDateTime ?? (start > DateTime.MaxValue.AddDays(-7) ? DateTime.MaxValue : start.AddDays(7));
        if (end <= start || end - start > TimeSpan.FromDays(31))
            return BadRequest(new ProblemDetails { Title = "Choose a schedule window of up to 31 days." });
        return Ok(await schedules.ListAsync(FieldScope.FromPrincipal(User), start, end, page, pageSize, ct));
    }

    [Authorize(Policy = Permissions.ShiftsManage)]
    [HttpPost("shift-schedules")]
    public async Task<IActionResult> Schedule(ShiftScheduleInput input, CancellationToken ct) =>
        AsResponse(await schedules.SaveAsync(FieldScope.FromPrincipal(User), null, input, ct));

    [Authorize(Policy = Permissions.ShiftsManage)]
    [HttpPut("shift-schedules/{id:guid}")]
    public async Task<IActionResult> Reschedule(Guid id, ShiftScheduleInput input, CancellationToken ct) =>
        AsResponse(await schedules.SaveAsync(FieldScope.FromPrincipal(User), id, input, ct));

    [Authorize(Policy = Permissions.ShiftsManage)]
    [HttpDelete("shift-schedules/{id:guid}")]
    public async Task<IActionResult> CancelSchedule(Guid id, CancellationToken ct)
    {
        var result = await schedules.CancelAsync(FieldScope.FromPrincipal(User), id, ct);
        return result.Status == TrackingStatus.Success ? NoContent() : AsResponse(result);
    }

    private IActionResult AsResponse(TrackingResult result)
    {
        if (result.Status == TrackingStatus.Success) return Ok(result.Data);
        if (result.Status == TrackingStatus.Duplicate) return NoContent();
        var code = result.Status switch
        {
            TrackingStatus.Forbidden => 403,
            TrackingStatus.Missing => 404,
            TrackingStatus.Conflict => 409,
            _ => 400
        };
        return StatusCode(code, new ProblemDetails { Status = code, Title = result.Message });
    }
}
