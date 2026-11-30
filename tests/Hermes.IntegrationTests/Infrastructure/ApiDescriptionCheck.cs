using System.Text;
using Hermes.UnitTests.TestHelpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// Compares all responses in the integration tests with the description of the API (L41). If something is different, the
/// request of the test fails.
/// </summary>
internal sealed class ApiDescriptionCheck : IStartupFilter
{
    private static readonly ApiDescription _description = new();

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(CheckAsync);
        next(app);
    };

    /// <summary>
    /// Sends the response after the check, so it can still be replaced by an error.
    /// </summary>
    private static async Task CheckAsync(HttpContext context, RequestDelegate next)
    {
        Stream client = context.Response.Body;
        using MemoryStream body = new();
        context.Response.Body = body;
        try
        {
            await next(context);

            // The server also sends what is written when the request has already been canceled because it took too long.
            await context.Response.BodyWriter.FlushAsync();
        }
        finally
        {
            context.Response.Body = client;
        }

        // Nobody gets this response.
        if (context.RequestAborted.IsCancellationRequested)
            return;

        HttpRequest request = context.Request;
        HttpResponse response = context.Response;
        IReadOnlyList<string> differences = _description.CompareResponse(
            request.Method, request.Path, response.StatusCode, response.ContentType, Encoding.UTF8.GetString(body.ToArray()));
        if (differences.Count > 0)
        {
            throw new InvalidOperationException(
                $"docs/api/openapi.json does not match {request.Method} {request.Path} ({response.StatusCode}): {string.Join("; ", differences)}");
        }

        body.Position = 0;
        await body.CopyToAsync(client);
    }
}
