using System.Data;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Stores the counters for the news API in MySQL. The API and the worker already share this database, and the counters
/// survive a restart.
/// </summary>
/// <param name="db">The database context.</param>
public sealed class NewsApiUsageRepository(HermesDbContext db) : INewsApiUsageStore
{
    /// <inheritdoc />
    public async ValueTask<bool> TryReserveRequestAsync(
        DateOnly day,
        IReadOnlyList<NewsApiUsageLimit> limits,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        await CreateMissingCountersAsync(day, limits, cancellationToken).ConfigureAwait(false);

        // Each update finds its row by primary key and only locks this row until the transaction ends. Because all requests
        // use the same order, they wait for each other and cannot cause a deadlock.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        foreach (NewsApiUsageLimit limit in limits)
        {
            int counted = await db.NewsApiUsage
                .Where(usage => usage.Day == day && usage.Scope == limit.Scope && usage.Requests < limit.MaxRequests)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(usage => usage.Requests, usage => usage.Requests + 1),
                    cancellationToken)
                .ConfigureAwait(false);

            // Without a commit, counters that were already increased go back to their old values.
            if (counted == 0)
                return false;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Creates missing counters. Whenever it creates one, e.g. for the first request of a day, it also deletes old counters.
    /// Each statement runs on its own, so its locks are released before the request is counted. This prevents deadlocks:
    /// if the delete has to wait for the first counter of the current day, it keeps that row locked until its transaction ends.
    /// </summary>
    private async Task CreateMissingCountersAsync(
        DateOnly day,
        IReadOnlyList<NewsApiUsageLimit> limits,
        CancellationToken cancellationToken)
    {
        int created = 0;
        foreach (NewsApiUsageLimit limit in limits)
        {
            created += await db.Database
                .ExecuteSqlAsync(
                    $"INSERT IGNORE INTO news_api_usage (Day, Scope, Requests) VALUES ({day}, {limit.Scope}, 0)",
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (created == 0)
            return;

        // Old counters are no longer needed, and they show which users searched on which day. Yesterday's counters are kept,
        // because the clocks of the API and the worker can differ slightly around midnight.
        DateOnly oldestDay = day.AddDays(-1);
        await db.NewsApiUsage
            .Where(usage => usage.Day < oldestDay)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
