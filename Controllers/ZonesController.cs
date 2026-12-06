using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Infrastructure;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Route(ApiResponse.RoutePrefix + "/zones")]
public sealed class ZonesController(ZoneService zones) : ControllerBase
{
    private static readonly JsonSerializerOptions GeoJsonOptions = new(JsonSerializerDefaults.Web);

    [Authorize(Policy = Permissions.ZonesView)]
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct,
        [FromQuery, StringLength(100)] string? search = null, [FromQuery] bool? active = null,
        [FromQuery, Range(1, 100000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20,
        [FromQuery, RegularExpression("^(-?code|-?name)$")] string sort = "code") =>
        Ok(await zones.ListAsync(search, active, sort, page, pageSize, ct));

    [Authorize(Policy = Permissions.ZonesView)]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct) =>
        await zones.GetAsync(id, ct) is { } zone ? Ok(zone) : NotFound();

    [Authorize(Policy = Permissions.ZonesView)]
    [Authorize(Policy = Permissions.CustomersView)]
    [HttpGet("{id:guid}/customers")]
    public async Task<IActionResult> Customers(Guid id, CancellationToken ct,
        [FromQuery, Range(1, 100000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20) =>
        await zones.GetCustomersAsync(id, page, pageSize, ct) is { } customers ? Ok(customers) : NotFound();

    [Authorize(Policy = Permissions.ZonesCreate)]
    [HttpPost]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> Create(ZoneInput input, CancellationToken ct)
    {
        var result = await zones.SaveAsync(input, null, SecurityAdministrationService.Subject(User), ct);
        return result.Zone is { } zone ? CreatedAtAction(nameof(Details), new { id = zone.Zone.Id }, zone) : Failure(result);
    }

    [Authorize(Policy = Permissions.ZonesUpdate)]
    [HttpPut("{id:guid}")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> Update(Guid id, ZoneInput input, CancellationToken ct)
    {
        var result = await zones.SaveAsync(input, id, SecurityAdministrationService.Subject(User), ct);
        return result.Zone is { } zone ? Ok(zone) : Failure(result);
    }

    [Authorize(Policy = Permissions.ZonesDelete)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await zones.DeleteAsync(id, SecurityAdministrationService.Subject(User), ct);
        return result.Status == ZoneWriteStatus.Success ? NoContent() : Failure(result);
    }

    [Authorize(Policy = Permissions.ZonesCreate)]
    [HttpPost("import")]
    [Consumes("application/json", "application/geo+json")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> Import(ZoneFeatureCollection collection, CancellationToken ct)
    {
        var result = await zones.ImportAsync(collection, SecurityAdministrationService.Subject(User), ct);
        return result.Status == ZoneWriteStatus.Success ? Ok(new { result.Imported }) : Failure(result);
    }

    [Authorize(Policy = Permissions.ZonesView)]
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] Guid? id, CancellationToken ct)
    {
        var collection = await zones.ExportAsync(id, false, ct);
        return id.HasValue && collection.Features!.Length == 0 ? NotFound() :
            File(JsonSerializer.SerializeToUtf8Bytes(collection, GeoJsonOptions), "application/geo+json", "zones.geojson");
    }

    [Authorize(Policy = Permissions.ZonesView)]
    [HttpGet("overlay")]
    public async Task<IActionResult> Overlay(CancellationToken ct) => Ok(await zones.ExportAsync(null, true, ct));

    private IActionResult Failure(ZoneWriteResult result)
    {
        var status = result.Status switch
        {
            ZoneWriteStatus.Invalid => StatusCodes.Status400BadRequest,
            ZoneWriteStatus.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status404NotFound
        };
        return StatusCode(status, new ProblemDetails { Status = status, Title = result.Message });
    }
}
