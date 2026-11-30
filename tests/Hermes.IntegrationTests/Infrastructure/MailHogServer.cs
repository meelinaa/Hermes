using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Hermes.Application.Options.Email;
using Hermes.Notifications.Adapters.Outbound.Email;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using Polly.Registry;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// MailHog container for tests that deliver real mails over SMTP and check what arrived.
/// </summary>
public sealed class MailHogServer : IAsyncDisposable
{
    private const int SMTP_PORT = 1025;
    private const int HTTP_PORT = 8025;

    private readonly ResiliencePipelineRegistry<string> _pipelines = new();

    private readonly IContainer _container = new ContainerBuilder("mailhog/mailhog:v1.0.1")
        .WithPortBinding(SMTP_PORT, assignRandomHostPort: true)
        .WithPortBinding(HTTP_PORT, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(HTTP_PORT).ForPath("/api/v2/messages")))
        .WithCleanUp(true)
        .Build();

    public string Host => _container.Hostname;

    public int SmtpPort => _container.GetMappedPublicPort(SMTP_PORT);

    public Task StartAsync() => _container.StartAsync();

    public async ValueTask DisposeAsync()
    {
        _pipelines.Dispose();
        await _container.DisposeAsync();
    }

    /// <summary>
    /// Creates the real SMTP client for this server, without automatic retries.
    /// </summary>
    /// <param name="port">A different port, e.g. a closed one to simulate an outage.</param>
    public SmtpEmailClient CreateSmtpClient(int? port = null)
    {
        _pipelines.TryAddBuilder(SmtpEmailClient.PIPELINE_NAME, (_, _) => { });
        return new SmtpEmailClient(
            new EmailOptions
            {
                Host = _container.Hostname,
                Port = port ?? _container.GetMappedPublicPort(SMTP_PORT),
                DefaultFromAddress = "news@hermes.test",
                DefaultFromName = "Hermes",
                DefaultReplyToAddress = "noreply@hermes.test",
                DefaultReplyToName = "Hermes",
                XMailer = "Hermes/Tests",
            },
            _pipelines,
            NullLogger<SmtpEmailClient>.Instance);
    }

    /// <summary>
    /// Returns the mails that arrived for a recipient, newest first, parsed from the raw data sent over SMTP.
    /// </summary>
    public async Task<List<MimeMessage>> GetMailsAsync(string recipient)
    {
        using HttpClient client = new() { BaseAddress = new Uri($"http://{_container.Hostname}:{_container.GetMappedPublicPort(HTTP_PORT)}") };
        using JsonDocument response = await client.GetFromJsonAsync<JsonDocument>("/api/v2/messages?limit=250")
            ?? throw new InvalidOperationException("MailHog returned no content.");

        List<MimeMessage> mails = [];
        foreach (JsonElement item in response.RootElement.GetProperty("items").EnumerateArray())
        {
            JsonElement raw = item.GetProperty("Raw");
            if (raw.GetProperty("To").EnumerateArray().All(to => to.GetString() != recipient))
                continue;

            using MemoryStream data = new(Encoding.UTF8.GetBytes(raw.GetProperty("Data").GetString()!));
            mails.Add(await MimeMessage.LoadAsync(data));
        }

        return mails;
    }
}
