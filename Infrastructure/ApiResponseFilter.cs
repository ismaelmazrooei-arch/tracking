using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.WebUtilities;

namespace VisitorTracking.Api.Infrastructure;

public sealed class ApiResponseFilter : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (!ApiResponse.IsVersioned(context.HttpContext.Request) || context.Result is not ObjectResult result)
            return;

        var statusCode = result.StatusCode ?? StatusCodes.Status200OK;
        result.DeclaredType = typeof(ApiResponse);
        if (statusCode < StatusCodes.Status400BadRequest)
        {
            result.Value = ApiResponse.Create(context.HttpContext, statusCode, result.Value);
            return;
        }

        var problem = result.Value as ProblemDetails;
        var errors = problem is ValidationProblemDetails validation
            ? validation.Errors.SelectMany(field => field.Value.Select(error => $"{field.Key}: {error}")).ToArray()
            : null;
        result.Value = ApiResponse.Create(context.HttpContext, statusCode,
            message: problem?.Title ?? ReasonPhrases.GetReasonPhrase(statusCode), errors: errors);
        result.ContentTypes.Clear();
    }

    public void OnResultExecuted(ResultExecutedContext context) { }
}
