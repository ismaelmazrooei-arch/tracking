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
public sealed class VisitPlansController(VisitService visits, FieldVisibility visibility) : ControllerBase
{
    [Authorize(Policy = Permissions.VisitsView)]
    [HttpGet("visit-plans")]
    public async Task<IActionResult> List(CancellationToken ct, [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null,
        [FromQuery, Range(1, 100000)] int page = 1, [FromQuery, Range(1, 50)] int pageSize = 10)
    {
        var start = from ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var end = to ?? start;
        if (end < start || end.DayNumber - start.DayNumber > 31)
            return BadRequest(new ProblemDetails { Title = "Choose a date range of up to 32 calendar days." });
        return Ok(await visits.ListAsync(visibility.Current, start, end, page, pageSize, ct));
    }

    [Authorize(Policy = Permissions.VisitsManage)]
    [HttpPost("visit-plans")]
    public async Task<IActionResult> Create(VisitPlanInput input, CancellationToken ct) =>
        Result(await visits.SaveAsync(visibility.Current, null, input, ct));

    [Authorize(Policy = Permissions.VisitsView)]
    [HttpGet("routes/{planId:guid}")]
    public async Task<IActionResult> Route(Guid planId, CancellationToken ct) =>
        await visits.RouteAsync(visibility.Current, planId, ct) is { } route ? Ok(route) : NotFound();

    [Authorize(Policy = Permissions.VisitsManage)]
    [HttpPut("visit-plans/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, VisitPlanInput input, CancellationToken ct) =>
        Result(await visits.SaveAsync(visibility.Current, id, input, ct));

    [Authorize(Policy = Permissions.VisitsPerform)]
    [HttpPost("visits/{id:guid}/check-in")]
    public async Task<IActionResult> CheckIn(Guid id, VisitProgressInput input, CancellationToken ct) =>
        Result(await visits.ProgressAsync(visibility.Current, id, true, input, ct));

    [Authorize(Policy = Permissions.VisitsPerform)]
    [HttpPost("visits/{id:guid}/check-out")]
    public async Task<IActionResult> CheckOut(Guid id, VisitProgressInput input, CancellationToken ct) =>
        Result(await visits.ProgressAsync(visibility.Current, id, false, input, ct));

    [Authorize(Policy = Permissions.VisitsManage)]
    [HttpPut("visits/{id:guid}/disposition")]
    public async Task<IActionResult> Dispose(Guid id, VisitDisposition input, CancellationToken ct) =>
        Result(await visits.DisposeAsync(visibility.Current, id, input.Status, ct));

    private IActionResult Result(TrackingResult result)
    {
        if (result.Status == TrackingStatus.Success) return Ok(result.Data);
        var status = result.Status switch
        {
            TrackingStatus.Forbidden => 403,
            TrackingStatus.Missing => 404,
            TrackingStatus.Conflict => 409,
            _ => 400
        };
        return StatusCode(status, new ProblemDetails { Status = status, Title = result.Message });
    }
}
