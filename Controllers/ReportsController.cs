using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorTracking.Api.Infrastructure;
using VisitorTracking.Api.Repositories;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Route(ApiResponse.RoutePrefix)]
[Authorize(Policy = Permissions.ReportsView)]
[ResponseCache(NoStore = true)]
public sealed class ReportsController(ReportRepository reports, FieldVisibility visibility,
    IAuthorizationService authorization) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard(CancellationToken ct, [FromQuery] DateOnly? today = null)
    {
        var notices = (await authorization.AuthorizeAsync(User, Permissions.NotificationsView)).Succeeded;
        return Ok(await reports.DashboardAsync(visibility.Current, today ?? DateOnly.FromDateTime(DateTime.UtcNow), notices, ct));
    }

    [HttpGet("reports/visits")]
    public async Task<IActionResult> Visits([FromQuery] ReportFilter filter, CancellationToken ct,
        [FromQuery, Range(1, 100000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 25)
    {
        var validated = Validate(filter);
        return validated is null ? Invalid() : Ok(await reports.VisitRowsAsync(visibility.Current, validated, page, pageSize, ct));
    }

    [HttpGet("reports/visits/export")]
    public async Task<IActionResult> Export([FromQuery] ReportFilter filter, CancellationToken ct, [FromQuery] string format = "csv")
    {
        var validated = Validate(filter);
        if (validated is null) return Invalid();
        var records = await reports.VisitRowsAsync(visibility.Current, validated, 1, 5000, ct);
        if (records.TotalCount > 5000)
            return BadRequest(new ProblemDetails { Title = "Narrow the report to at most 5,000 visits before exporting." });
        if (format.Equals("xlsx", StringComparison.OrdinalIgnoreCase))
            return File(VisitSpreadsheet.Write(records.Items),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "visits.xlsx");
        if (!format.Equals("csv", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new ProblemDetails { Title = "Choose csv or xlsx." });
        var csv = new StringBuilder("\uFEFF").AppendJoin(',', VisitSpreadsheet.Columns).Append("\r\n");
        foreach (var row in records.Items)
        {
            var fields = VisitSpreadsheet.Values(row);
            fields[1] = CustomerCsv.Cell(fields[1]);
            fields[5] = CustomerCsv.Cell(fields[5]);
            fields[11] = CustomerCsv.Cell(fields[11]);
            csv.AppendJoin(',', fields).Append("\r\n");
        }
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", "visits.csv");
    }

    [HttpGet("reports/customers")]
    public async Task<IActionResult> Customers([FromQuery] ReportFilter filter, CancellationToken ct,
        [FromQuery] bool? visited = null, [FromQuery, Range(1, 100000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25)
    {
        var validated = Validate(filter);
        return validated is null ? Invalid() :
            Ok(await reports.CustomerRowsAsync(visibility.Current, validated, visited, page, pageSize, ct));
    }

    private static ReportFilter? Validate(ReportFilter filter)
    {
        var from = filter.From ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var to = filter.To ?? from;
        return to < from || to.DayNumber - from.DayNumber >= 93 ||
            filter.Status.HasValue && !Enum.IsDefined(filter.Status.Value) ? null : filter with { From = from, To = to };
    }

    private IActionResult Invalid() => BadRequest(new ProblemDetails { Title = "Choose a range of up to 93 calendar days and a valid status." });
}
