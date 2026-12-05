namespace Hermes.Application.Logging;

/// <summary>
/// The default format of log entries in the console of the API and the worker.
/// </summary>
public static class ConsoleLogFormat
{
    /// <summary>
    /// Ends with the correlation ID and the trace ID. With them, all entries of a request and its jobs can be found.
    /// </summary>
    public const string TEMPLATE =
        "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj} {" + CorrelationIdConstants.LOG_PROPERTY + "} {TraceId}{NewLine}{Exception}";
}
