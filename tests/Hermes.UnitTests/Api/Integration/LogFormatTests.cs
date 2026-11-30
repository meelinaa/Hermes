using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api;
using Hermes.UnitTests.TestHelpers;
using Hermes.Worker.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using Serilog;
using Serilog.Context;
using Xunit;

namespace Hermes.UnitTests.Api.Integration;

/// <summary>
/// Tests with the real settings that all log entries of a request and its jobs can be found (L40). Other tests may write
/// to the console at the same time, so these tests only use the entry with their own ID.
/// </summary>
[Collection(nameof(ApiHostCollection))]
public sealed class LogFormatTests(InMemoryApiWebApplicationFactory factory) : IClassFixture<InMemoryApiWebApplicationFactory>
{
    private static readonly Dictionary<string, string?> _jsonSettings = new()
    {
        ["Serilog:WriteTo:0:Name"] = "Console",
        ["Serilog:WriteTo:0:Args:formatter"] = "Serilog.Formatting.Compact.RenderedCompactJsonFormatter, Serilog.Formatting.Compact",
    };

    private readonly string _correlationId = $"test-{Guid.NewGuid():N}";

    /// <summary>
    /// Tests that the entry contains the correlation ID and the same trace ID as the error in the response.
    /// </summary>
    [Fact]
    public async Task Api_Should_LogIdsOfRequest()
    {
        // Act
        (string entry, string traceId) = await CaptureEntryAsync("Unhandled exception", () => CauseErrorAsync(factory));

        // Assert
        Assert.StartsWith("[20", entry);
        Assert.EndsWith($" {_correlationId} {traceId}", entry);
    }

    [Fact]
    public async Task Worker_Should_LogIdsOfJob()
    {
        // Act
        (string entry, string traceId) = await LogJobAsync([]);

        // Assert
        Assert.StartsWith("[20", entry);
        Assert.EndsWith($" {_correlationId} {traceId}", entry);
    }

    /// <summary>
    /// Tests that other outputs from the settings replace the one from the code, e.g. JSON.
    /// </summary>
    [Fact]
    public async Task Api_Should_OnlyLogJson_When_SettingsSayIt()
    {
        // Act
        (string entry, string traceId) = await CaptureEntryAsync("Unhandled exception", async () =>
        {
            using WebApplicationFactory<ApiWebApplicationMarker> api = factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(_jsonSettings)));
            return await CauseErrorAsync(api);
        });

        // Assert
        AssertJson(entry, traceId);
    }

    [Fact]
    public async Task Worker_Should_OnlyLogJson_When_SettingsSayIt()
    {
        // Act
        (string entry, string traceId) = await LogJobAsync(_jsonSettings);

        // Assert
        AssertJson(entry, traceId);
    }

    private void AssertJson(string entry, string traceId)
    {
        JsonElement json = JsonDocument.Parse(entry).RootElement;
        Assert.Equal(
            (_correlationId, traceId),
            (json.GetProperty("CorrelationId").GetString(), json.GetProperty("@tr").GetString()));
    }

    /// <summary>
    /// Lets signing in fail unexpectedly. The last entry of a request is not enough for these tests, because it always
    /// contains the correlation ID.
    /// </summary>
    /// <returns>The trace ID from the error in the response.</returns>
    private async Task<string> CauseErrorAsync(WebApplicationFactory<ApiWebApplicationMarker> api)
    {
        factory.AuthServiceMock
            .Setup(service => service.LoginAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("This error is part of the test."));
        using HttpClient client = api.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-Id", _correlationId);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { email = "erika@example.test", password = "secret" });
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        return problem.GetProperty("traceId").GetString()!.Split('-')[1];
    }

    private Task<(string Entry, string TraceId)> LogJobAsync(Dictionary<string, string?> settings) =>
        CaptureEntryAsync("The job has started.", () =>
        {
            Serilog.ILogger previousLogger = Log.Logger;
            try
            {
                HostApplicationBuilder builder = new(new HostApplicationBuilderSettings { DisableDefaults = true });
                using MemoryStream file = new(System.Text.Encoding.UTF8.GetBytes(RepositoryFiles.Read("src", "Hermes.Worker", "appsettings.json")));
                builder.Configuration.AddJsonStream(file).AddInMemoryCollection(settings);
                builder.UseHermesWorkerSerilog();
                using IHost host = builder.Build();

                using Activity job = new Activity("job").SetIdFormat(ActivityIdFormat.W3C).Start();
                using (LogContext.PushProperty("CorrelationId", _correlationId))
                    host.Services.GetRequiredService<ILogger<LogFormatTests>>().LogInformation("The job has started.");

                return Task.FromResult(job.TraceId.ToString());
            }
            finally
            {
                Log.Logger = previousLogger;
            }
        });

    /// <summary>
    /// Waits for the only entry with this message and the correlation ID. The API only writes it after the response.
    /// </summary>
    private async Task<(string Entry, string TraceId)> CaptureEntryAsync(string message, Func<Task<string>> action)
    {
        TextWriter console = Console.Out;
        using StringWriter output = new();
        TextWriter synchronized = TextWriter.Synchronized(output);
        Console.SetOut(synchronized);
        try
        {
            string traceId = await action();
            for (int attempt = 0; attempt < 200; attempt++)
            {
                string text;
                lock (synchronized)
                    text = output.ToString();

                IEnumerable<string> entries = text.ReplaceLineEndings("\n").Split('\n')
                    .Where(line => line.Contains(message) && line.Contains(_correlationId));
                if (entries.Any())
                    return (Assert.Single(entries), traceId);

                await Task.Delay(50);
            }
        }
        finally
        {
            Console.SetOut(console);
        }

        throw new TimeoutException($"There is no log entry with {_correlationId}, but only:{Environment.NewLine}{output}");
    }
}
