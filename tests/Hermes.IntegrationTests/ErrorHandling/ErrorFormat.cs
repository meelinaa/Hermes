using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Hermes.IntegrationTests.ErrorHandling;

/// <summary>
/// Checks the format that all errors of the API have. With their trace ID, the request can be found in the logs and traces.
/// </summary>
internal static class ErrorFormat
{
    /// <returns>The body of the error.</returns>
    public static async Task<JsonElement> AssertAsync(HttpStatusCode expected, HttpResponseMessage response)
    {
        Assert.Equal(
            (expected, "application/problem+json"),
            (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)expected, problem.GetProperty("status").GetInt32());
        Assert.All(
            ["type", "title", "traceId"],
            name => Assert.True(
                problem.TryGetProperty(name, out JsonElement value) && !string.IsNullOrWhiteSpace(value.GetString()),
                $"{name} is missing."));
        return problem;
    }
}
