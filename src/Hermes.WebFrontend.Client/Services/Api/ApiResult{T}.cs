namespace Hermes.WebFrontend.Client.Services.Api;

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
