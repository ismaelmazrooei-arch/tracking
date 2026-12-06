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
public sealed class CustomerManagementController(ICustomerService customers, VisitService visits, FieldVisibility visibility) : ControllerBase
{
    [Authorize(Policy = Permissions.CustomersView)]
    [HttpGet("customers")]
    public async Task<IActionResult> List([FromQuery] CustomerSearch filters, CancellationToken ct) =>
        Ok(await customers.ListAsync(filters, ct));

    [Authorize(Policy = Permissions.CustomersView)]
    [HttpGet("customers/{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct) =>
        await customers.DetailsAsync(id, ct) is { } customer ? Ok(customer) : NotFound();

    [Authorize(Policy = Permissions.CustomersView)]
    [Authorize(Policy = Permissions.VisitsView)]
    [HttpGet("customers/{id:guid}/visits")]
    public async Task<IActionResult> VisitHistory(Guid id, CancellationToken ct,
        [FromQuery, Range(1, 100000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 10) =>
        await visits.CustomerHistoryAsync(visibility.Current, id, page, pageSize, ct) is { } history ? Ok(history) : NotFound();

    [Authorize(Policy = Permissions.CustomersView)]
    [HttpGet("customers/map")]
    public async Task<IActionResult> Map(
        [FromQuery, Required] double? west, [FromQuery, Required] double? south,
        [FromQuery, Required] double? east, [FromQuery, Required] double? north, CancellationToken ct)
    {
        if (!Wgs84.IsValidPosition(west!.Value, south!.Value) || !Wgs84.IsValidPosition(east!.Value, north!.Value) ||
            south.Value >= north.Value || west.Value == east.Value)
            return BadRequest(new ProblemDetails { Title = "A valid map viewport is required." });
        var markers = await customers.MapAsync(west.Value, south.Value, east.Value, north.Value, ct);
        return Ok(new { Items = markers.Take(500), Truncated = markers.Count > 500 });
    }

    [Authorize(Policy = Permissions.CustomersCreate)]
    [HttpPost("customers")]
    public async Task<IActionResult> Create(CustomerInput input, CancellationToken ct)
    {
        var result = await customers.SaveAsync(input, null, SecurityAdministrationService.Subject(User), ct);
        return result.Customer is { } customer
            ? CreatedAtAction(nameof(Details), new { id = customer.Customer.Id }, customer) : Failure(result);
    }

    [Authorize(Policy = Permissions.CustomersUpdate)]
    [HttpPut("customers/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, CustomerInput input, CancellationToken ct)
    {
        var result = await customers.SaveAsync(input, id, SecurityAdministrationService.Subject(User), ct);
        return result.Customer is { } customer ? Ok(customer) : Failure(result);
    }

    [Authorize(Policy = Permissions.CustomersDelete)]
    [HttpDelete("customers/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await customers.DeleteAsync(id, SecurityAdministrationService.Subject(User), ct);
        return result.Status == CustomerStatus.Success ? NoContent() : Failure(result);
    }

    [Authorize(Policy = Permissions.CustomersCreate)]
    [HttpPost("customers/import")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(1_100_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 1_000_000)]
    public async Task<IActionResult> Import(IFormFile file, CancellationToken ct)
    {
        if (file.Length is <= 0 or > 1_000_000)
            return BadRequest(new ProblemDetails { Title = "Supply a CSV file no larger than 1 MB." });
        await using var stream = file.OpenReadStream();
        var result = await customers.ImportAsync(stream, SecurityAdministrationService.Subject(User), ct);
        return result.Status == CustomerStatus.Success ? Ok(new { result.Imported }) : Failure(result);
    }

    [Authorize(Policy = Permissions.CustomersView)]
    [HttpGet("customers/export")]
    public async Task<IActionResult> Export([FromQuery] CustomerSearch filters, CancellationToken ct)
    {
        var csv = await customers.ExportAsync(filters, ct);
        return csv is null
            ? BadRequest(new ProblemDetails { Title = "Filter the results to export at most 10,000 customers." })
            : File(csv, "text/csv; charset=utf-8", "customers.csv");
    }

    [Authorize(Policy = Permissions.CustomersView)]
    [HttpGet("customer-categories")]
    public async Task<IActionResult> Categories(CancellationToken ct) =>
        Ok(await customers.ListCategoriesAsync(ct));

    [Authorize(Policy = Permissions.CustomersView)]
    [HttpGet("customers/zones")]
    public async Task<IActionResult> CustomerZones(CancellationToken ct) =>
        Ok(await customers.ListZonesAsync(ct));

    [Authorize(Policy = Permissions.CustomersUpdate)]
    [HttpPost("customer-categories")]
    public async Task<IActionResult> CreateCategory(CategoryInput input, CancellationToken ct)
    {
        var result = await customers.SaveCategoryAsync(input, null, SecurityAdministrationService.Subject(User), ct);
        return result.Category is { } category ? StatusCode(StatusCodes.Status201Created, category) : Failure(result);
    }

    [Authorize(Policy = Permissions.CustomersUpdate)]
    [HttpPut("customer-categories/{id:guid}")]
    public async Task<IActionResult> UpdateCategory(Guid id, CategoryInput input, CancellationToken ct)
    {
        var result = await customers.SaveCategoryAsync(input, id, SecurityAdministrationService.Subject(User), ct);
        return result.Category is { } category ? Ok(category) : Failure(result);
    }

    private IActionResult Failure(CustomerResult result)
    {
        var status = result.Status switch
        {
            CustomerStatus.Invalid => StatusCodes.Status400BadRequest,
            CustomerStatus.Conflict => StatusCodes.Status409Conflict,
            CustomerStatus.Forbidden => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status404NotFound
        };
        return StatusCode(status, new ProblemDetails { Status = status, Title = result.Message });
    }
}
