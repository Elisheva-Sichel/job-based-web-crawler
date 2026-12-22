using Crawler.Api.Application;
using Crawler.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Crawler.Api.Http;

/// <summary>Maps domain exceptions to RFC 7807 problem responses; anything else is a 500 without internals.</summary>
internal sealed class ApiExceptionHandler(IProblemDetailsService problemDetails, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        ProblemDetails problem = exception switch
        {
            DomainValidationException ex => new ValidationProblemDetails(new Dictionary<string, string[]> { [ex.Field] = [ex.Message] })
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid request",
            },
            InvalidJobTransitionException ex => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Job is not in a state that allows this operation",
                Detail = $"The job is {ex.From}.",
            },
            ConcurrencyConflictException => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "The job was changed concurrently; please retry",
            },
            JobEnqueueFailedException ex => new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "The job could not be queued",
                Detail = $"Job {ex.JobId} was marked Failed. Please try again later.",
            },
            BadHttpRequestException ex => new ProblemDetails
            {
                Status = ex.StatusCode,
                Title = "Malformed request",
            },
            _ => new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Unexpected error",
            },
        };

        if (problem.Status >= 500)
        {
            logger.LogError(exception, "Request failed: {Title}", problem.Title);
        }
        else
        {
            logger.LogInformation("Request rejected ({Status}): {Message}", problem.Status, exception.Message);
        }

        http.Response.StatusCode = problem.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem, Exception = exception });
    }
}
