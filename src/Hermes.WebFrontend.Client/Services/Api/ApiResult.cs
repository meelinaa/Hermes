namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Tells whether a request was successful, and if not, what to show to the user.
/// </summary>
public record ApiResult
{
    /// <summary>Gets whether the request was successful.</summary>
    public bool IsSuccess { get; init; }

    /// <summary>Gets a German message for the user if the request failed.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Gets the type of the problem (RFC 9457) if the API returned one.</summary>
    public string? ProblemType { get; init; }

    /// <summary>Gets the HTTP status code if the request failed and there was an answer.</summary>
    public int? StatusCode { get; init; }

    /// <summary>Gets how long to wait before trying again, if the API returned this.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>Creates a successful result.</summary>
    public static ApiResult Success() => new() { IsSuccess = true };

    /// <summary>Creates a failed result.</summary>
    public static ApiResult Failure(string errorMessage, string? problemType = null, int? statusCode = null) =>
        new() { ErrorMessage = errorMessage, ProblemType = problemType, StatusCode = statusCode };
}

/// <summary>
/// An <see cref="ApiResult"/> that also contains the answer.
/// </summary>
/// <typeparam name="T">The type of the answer.</typeparam>
public sealed record ApiResult<T> : ApiResult
{
    /// <summary>Gets the answer if the request was successful.</summary>
    public T? Value { get; init; }

    /// <summary>Creates a successful result.</summary>
    public static ApiResult<T> Success(T value) => new() { IsSuccess = true, Value = value };

    /// <summary>Creates a failed result.</summary>
    public static new ApiResult<T> Failure(string errorMessage, string? problemType = null, int? statusCode = null) =>
        new() { ErrorMessage = errorMessage, ProblemType = problemType, StatusCode = statusCode };
}
