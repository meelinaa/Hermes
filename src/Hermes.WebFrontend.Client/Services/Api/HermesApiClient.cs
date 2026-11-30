using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Sends all requests to the API, so they are read in the same way, and users always learn in German why something failed.
/// </summary>
public sealed class HermesApiClient(HttpClient http, ILogger<HermesApiClient> logger)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>
    /// Sends a request whose answer has no content.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The address after "api/v1/".</param>
    /// <param name="content">The object to send as JSON, if any.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Whether it was successful, or the reason why not.</returns>
    public Task<ApiResult> SendAsync(
        HttpMethod method,
        string path,
        object? content = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(method, path, content, _ => Task.FromResult(ApiResult.Success()), cancellationToken);

    /// <summary>
    /// Sends a request and reads its answer.
    /// </summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The address after "api/v1/".</param>
    /// <param name="content">The object to send as JSON, if any.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The answer, or the reason why the request failed.</returns>
    public Task<ApiResult<T>> SendAsync<T>(
        HttpMethod method,
        string path,
        object? content = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(method, path, content, async response =>
        {
            T? answer = await response.Content.ReadFromJsonAsync<T>(_json, cancellationToken).ConfigureAwait(false);
            return ApiResult<T>.Success(answer ?? throw new JsonException("The answer is null."));
        }, cancellationToken);

    private async Task<TResult> SendAsync<TResult>(
        HttpMethod method,
        string path,
        object? content,
        Func<HttpResponseMessage, Task<TResult>> readAsync,
        CancellationToken cancellationToken)
        where TResult : ApiResult, new()
    {
        try
        {
            using HttpRequestMessage request = new(method, $"api/v1/{path}");
            if (content is not null)
                request.Content = JsonContent.Create(content, options: _json);

            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return await readAsync(response).ConfigureAwait(false);

            (string message, string? problemType) = await ApiResponseReader.ReadErrorAsync(response, cancellationToken).ConfigureAwait(false);
            return new TResult
            {
                ErrorMessage = message,
                ProblemType = problemType,
                StatusCode = (int)response.StatusCode,
                RetryAfter = response.Headers.RetryAfter?.Delta
            };
        }
        catch (Exception exception) when (exception.IsConnectionProblem(cancellationToken))
        {
            logger.LogWarning(exception, "There was no usable answer to {Method} {Path}.", method, path);
            return new TResult { ErrorMessage = ConnectionProblem.MESSAGE };
        }
    }
}
