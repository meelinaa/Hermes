namespace Hermes.Api.Hosting.Support.RateLimiting;

/// <summary>
/// The answer to a request over the rate limit.
/// </summary>
internal static class RateLimitResponse
{
    /// <summary>
    /// Writes 429 with ProblemDetails, and the wait time in <c>Retry-After</c> if it is known.
    /// </summary>
    /// <param name="context">The rejected request.</param>
    /// <param name="_">Not needed: writing the answer cannot be canceled.</param>
    public static ValueTask WriteAsync(OnRejectedContext context, CancellationToken _)
    {
        HttpContext httpContext = context.HttpContext;
        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
        {
            int seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }

        return httpContext.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails
            {
                // There is no default type for this status.
                Type = "https://tools.ietf.org/html/rfc6585#section-4",
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests.",
                Detail = "Rate limit exceeded. Please retry later."
            }
        });
    }
}
