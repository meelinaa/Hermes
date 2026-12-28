namespace Hermes.Api.Hosting.Support.Timeouts;

/// <summary>
/// The answer to a request that took too long.
/// </summary>
internal static class TimeoutResponse
{
    /// <summary>
    /// Writes 504 with ProblemDetails.
    /// </summary>
    /// <param name="context">The request.</param>
    public static Task WriteAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
        return context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status504GatewayTimeout,
                Title = "Gateway Timeout",
                Detail = "The server took too long to respond."
            }
        }).AsTask();
    }
}
