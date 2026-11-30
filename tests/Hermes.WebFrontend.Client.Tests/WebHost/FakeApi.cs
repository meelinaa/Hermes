using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Hermes.WebFrontend.Client.Tests.WebHost;

/// <summary>
/// A small real API for tests of the website. It shows which requests arrive, and the tests decide how it responds.
/// </summary>
internal sealed class FakeApi : IAsyncDisposable
{
    private readonly WebApplication _app;

    private FakeApi()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.Map("/api/v1/{**path}", async (string path, HttpContext context) =>
        {
            using StreamReader reader = new(context.Request.Body);
            Requests.Enqueue(new ApiRequest(
                context.Request.Method,
                path,
                context.Request.QueryString.Value!,
                await reader.ReadToEndAsync(),
                // Copied, because the original headers are reused later.
                context.Request.Headers.ToDictionary(header => header.Key, header => header.Value.ToString(), StringComparer.OrdinalIgnoreCase)));
            return Responses.TryGetValue(path, out Func<HttpContext, Task<IResult>>? respond)
                ? await respond(context)
                : Results.NoContent();
        });
    }

    public string Address => _app.Urls.Single();

    /// <summary>All requests in the order in which they arrived.</summary>
    public ConcurrentQueue<ApiRequest> Requests { get; } = new();

    /// <summary>The responses by path, e.g. "auth/login". The default is 204.</summary>
    public ConcurrentDictionary<string, Func<HttpContext, Task<IResult>>> Responses { get; } = new();

    public static async Task<FakeApi> StartAsync()
    {
        FakeApi api = new();
        await api._app.StartAsync();
        return api;
    }

    public void RespondWith(string path, IResult response) => Responses[path] = _ => Task.FromResult(response);

    /// <summary>Closes the connection without any response, as if the API stopped at this moment.</summary>
    public void Fail(string path) => Responses[path] = context =>
    {
        context.Abort();
        return Task.FromResult(Results.Empty);
    };

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    /// <summary>A request that has arrived. The path is the part after "/api/v1/".</summary>
    internal sealed record ApiRequest(string Method, string Path, string Query, string Body, IReadOnlyDictionary<string, string> Headers)
    {
        public string? GetHeader(string name) => Headers.GetValueOrDefault(name);
    }
}
