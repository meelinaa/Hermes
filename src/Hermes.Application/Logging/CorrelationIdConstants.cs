namespace Hermes.Application.Logging;

/// <summary>
/// Where the correlation ID of a request is kept. The API writes it into the log entries of the request and passes it to the
/// jobs of the request, and the worker writes it into the log entries of these jobs. So all entries can be found together.
/// </summary>
public static class CorrelationIdConstants
{
    /// <summary>The property of the log entries, in the API and in the worker.</summary>
    public const string LOG_PROPERTY = "CorrelationId";

    /// <summary>The key in <c>HttpContext.Items</c>, where the API keeps it during the request.</summary>
    public const string HTTP_CONTEXT_ITEM_KEY = "CorrelationId";

    /// <summary>The parameter of the jobs that a request creates.</summary>
    public const string JOB_PARAMETER_NAME = "CorrelationId";
}
