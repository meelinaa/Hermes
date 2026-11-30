using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Hermes.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Trace;
using Xunit;

namespace Hermes.UnitTests.Api.Integration;

/// <summary>
/// Tests what the API records for OpenTelemetry. Nobody receives it in these tests, so they do not wait long for this.
/// </summary>
[Collection(nameof(ApiHostCollection))]
public sealed class ApiTelemetryTests(InMemoryApiWebApplicationFactory factory) : IClassFixture<InMemoryApiWebApplicationFactory>
{
    /// <summary>
    /// Tests that traces contain requests without their secrets. Anybody could unsubscribe the user with the link. There
    /// are no traces for health checks, because there would be too many of them.
    /// </summary>
    [Fact]
    public async Task Traces_Should_ContainRequestsWithoutSecrets()
    {
        // Arrange
        ActivityCollector collector = new();
        await using (WebApplicationFactory<ApiWebApplicationMarker> api = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("OpenTelemetry:Enabled", "true");
            builder.UseSetting("OpenTelemetry:OtlpEndpoint", "http://127.0.0.1:9");
            builder.ConfigureTestServices(services => services
                .PostConfigure<OtlpExporterOptions>(options => options.TimeoutMilliseconds = 100)
                .ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(collector)));
        }))
        {
            using HttpClient client = api.CreateClient();
            client.DefaultRequestHeaders.Add("Authorization", "Bearer secret-token");

            // Act: the link is not valid, but the API checks it
            using HttpResponseMessage health = await client.GetAsync("/health/live");
            using HttpResponseMessage page = await client.GetAsync("/api/v1/newsletter-subscriptions/unsubscribe?token=secret-link");
            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.BadRequest), (health.StatusCode, page.StatusCode));
        }

        // Assert
        Activity request = Assert.Single(collector.Activities, activity => activity.Kind == ActivityKind.Server);
        Assert.Equal("/api/v1/newsletter-subscriptions/unsubscribe", request.GetTagItem("url.path"));
        Assert.Equal("?token=Redacted", request.GetTagItem("url.query"));
        Assert.DoesNotContain(request.TagObjects, tag => tag.Value?.ToString()?.Contains("secret") == true);
    }

    private sealed class ActivityCollector : BaseProcessor<Activity>
    {
        public ConcurrentQueue<Activity> Activities { get; } = new();

        public override void OnEnd(Activity data) => Activities.Enqueue(data);
    }
}
