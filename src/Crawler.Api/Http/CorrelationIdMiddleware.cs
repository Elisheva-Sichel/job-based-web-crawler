using Crawler.Infrastructure.Observability;

namespace Crawler.Api.Http;

/// <summary>
/// Reads X-Correlation-Id (or creates one), echoes it in the response, and puts it in the log scope
/// for the whole request. The same id travels in the Kafka message so worker logs can be joined.
/// </summary>
internal sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = CorrelationId.FromHeaderOrNew(context.Request.Headers[CorrelationId.HeaderName]);
        context.Items[CorrelationId.LogProperty] = correlationId;
        context.Response.Headers[CorrelationId.HeaderName] = correlationId;

        using (logger.BeginScope(new Dictionary<string, object> { [CorrelationId.LogProperty] = correlationId }))
        {
            await next(context);
        }
    }
}
