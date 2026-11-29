using Hermes.Application.Options.External;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hermes.Infrastructure.Adapters.Outbound.External.Demo;

/// <summary>
/// Logs a warning when a host starts in demo mode, because it then uses made-up articles instead of real news.
/// </summary>
public sealed class DemoModeStartupWarning(IOptions<NewsDataIoOptions> options, ILogger<DemoModeStartupWarning> logger) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Value.DemoMode)
            logger.LogWarning("Demo mode is on (NewsDataIo:DemoMode). Live searches and newsletters contain made-up articles instead of real news.");

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
