using System.Diagnostics;

namespace VisitorTracking.Api.Infrastructure;

public sealed record ApiResponse(bool Success, object? Data, string Message, IReadOnlyList<string> Errors, string TraceId)
{
    public const string RoutePrefix = "api/v1";

    public static bool IsVersioned(HttpRequest request) =>
        request.Path.StartsWithSegments("/" + RoutePrefix);

    public static ApiResponse Create(
        HttpContext context, int statusCode, object? data = null, string message = "", IReadOnlyList<string>? errors = null)
    {
        var success = statusCode < StatusCodes.Status400BadRequest;
        return new(success, success ? data : null, message, errors ?? [],
            Activity.Current?.Id ?? context.TraceIdentifier);
    }
}
