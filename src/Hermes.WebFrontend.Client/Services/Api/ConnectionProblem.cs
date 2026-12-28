namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Recognizes requests without a usable answer. Nobody knows whether Hermes has processed them.
/// </summary>
public static class ConnectionProblem
{
    /// <summary>The message for the user.</summary>
    public static string Message => Texts.ErrorNotReachable;

    /// <summary>
    /// Returns whether Hermes could not be reached, took too long, or the answer was not from Hermes but e.g. from the login
    /// page of a Wi-Fi network. Canceling a request is not a problem.
    /// </summary>
    /// <param name="exception">The exception that the request caused.</param>
    /// <param name="cancellationToken">The token that can cancel the request.</param>
    public static bool IsConnectionProblem(this Exception exception, CancellationToken cancellationToken = default) => exception switch
    {
        HttpRequestException or JsonException => true,
        OperationCanceledException => !cancellationToken.IsCancellationRequested,
        _ => false
    };
}
