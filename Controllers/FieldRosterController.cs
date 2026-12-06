using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Infrastructure;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Route(ApiResponse.RoutePrefix)]
[ResponseCache(NoStore = true)]
public sealed class FieldRosterController(FieldRosterService roster) : ControllerBase
{
    [Authorize(Policy = Permissions.VisitorsView)]
    [HttpGet("visitors")]
    public async Task<IActionResult> Visitors([FromQuery] FieldRosterSearch filters, CancellationToken ct) =>
        Ok(await roster.MembersAsync(false, filters, ct));

    [Authorize(Policy = Permissions.VisitorsView)]
    [HttpGet("visitors/{id:guid}")]
    public async Task<IActionResult> Visitor(Guid id, CancellationToken ct) =>
        await roster.MemberAsync(id, false, ct) is { } member ? Ok(member) : NotFound();

    [Authorize(Policy = Permissions.VisitorsManage)]
    [Authorize(Policy = Permissions.TeamsManage)]
    [HttpPut("visitors/{id:guid}")]
    public async Task<IActionResult> UpdateVisitor(Guid id, FieldMemberInput input, CancellationToken ct) =>
        AsResponse(await roster.SaveMemberAsync(id, false, input, ct));

    [Authorize(Policy = Permissions.VisitorsManage)]
    [Authorize(Policy = Permissions.ZonesAssign)]
    [HttpPut("visitors/{id:guid}/zones")]
    public async Task<IActionResult> AssignVisitorZones(Guid id, ZoneAssignmentInput input, CancellationToken ct) =>
        AsResponse(await roster.AssignVisitorZonesAsync(id, input.ZoneIds!, ct));

    [Authorize(Policy = Permissions.TeamsView)]
    [HttpGet("supervisors")]
    public async Task<IActionResult> Supervisors([FromQuery] FieldRosterSearch filters, CancellationToken ct) =>
        Ok(await roster.MembersAsync(true, filters, ct));

    [Authorize(Policy = Permissions.TeamsView)]
    [HttpGet("supervisors/{id:guid}")]
    public async Task<IActionResult> Supervisor(Guid id, CancellationToken ct) =>
        await roster.MemberAsync(id, true, ct) is { } member ? Ok(member) : NotFound();

    [Authorize(Policy = Permissions.TeamsManage)]
    [HttpPut("supervisors/{id:guid}")]
    public async Task<IActionResult> UpdateSupervisor(Guid id, FieldMemberInput input, CancellationToken ct) =>
        AsResponse(await roster.SaveMemberAsync(id, true, input, ct));

    [Authorize(Policy = Permissions.TeamsView)]
    [HttpGet("teams")]
    public async Task<IActionResult> Teams([FromQuery] FieldRosterSearch filters, CancellationToken ct) =>
        Ok(await roster.TeamsAsync(filters, ct));

    [Authorize(Policy = Permissions.TeamsView)]
    [HttpGet("teams/{id:guid}")]
    public async Task<IActionResult> Team(Guid id, CancellationToken ct) =>
        await roster.TeamAsync(id, ct) is { } team ? Ok(team) : NotFound();

    [Authorize(Policy = Permissions.TeamsView)]
    [HttpGet("teams/options")]
    public async Task<IActionResult> Options(CancellationToken ct) => Ok(await roster.OptionsAsync(ct));

    [Authorize(Policy = Permissions.TeamsManage)]
    [HttpPost("teams")]
    public async Task<IActionResult> CreateTeam(TeamInput input, CancellationToken ct)
    {
        var result = await roster.SaveTeamAsync(null, input, ct);
        return result.Data is TeamDetail team ? CreatedAtAction(nameof(Team), new { id = team.Id }, team) : AsResponse(result);
    }

    [Authorize(Policy = Permissions.TeamsManage)]
    [HttpPut("teams/{id:guid}")]
    public async Task<IActionResult> UpdateTeam(Guid id, TeamInput input, CancellationToken ct) =>
        AsResponse(await roster.SaveTeamAsync(id, input, ct));

    [Authorize(Policy = Permissions.TeamsManage)]
    [Authorize(Policy = Permissions.ZonesAssign)]
    [HttpPut("teams/{id:guid}/zones")]
    public async Task<IActionResult> AssignTeamZones(Guid id, ZoneAssignmentInput input, CancellationToken ct) =>
        AsResponse(await roster.AssignTeamZonesAsync(id, input.ZoneIds!, ct));

    [Authorize(Policy = Permissions.CustomersView)]
    [Authorize(Policy = Permissions.CustomersAssign)]
    [HttpGet("customers/{id:guid}/visitor")]
    public async Task<IActionResult> CustomerAssignment(Guid id, CancellationToken ct) =>
        AsResponse(await roster.CustomerAssignmentAsync(id, ct));

    [Authorize(Policy = Permissions.CustomersView)]
    [Authorize(Policy = Permissions.CustomersAssign)]
    [HttpPut("customers/{id:guid}/visitor")]
    public async Task<IActionResult> AssignCustomer(Guid id, CustomerVisitorInput input, CancellationToken ct) =>
        AsResponse(await roster.AssignCustomerAsync(id, input.VisitorId, ct));

    private IActionResult AsResponse(RosterResult result)
    {
        if (result.Status == RosterStatus.Success)
            return result.Data is null ? NoContent() : Ok(result.Data);
        var status = result.Status switch
        {
            RosterStatus.Invalid => StatusCodes.Status400BadRequest,
            RosterStatus.Forbidden => StatusCodes.Status403Forbidden,
            RosterStatus.Missing => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status409Conflict
        };
        return StatusCode(status, new ProblemDetails { Status = status, Title = result.Message });
    }
}
