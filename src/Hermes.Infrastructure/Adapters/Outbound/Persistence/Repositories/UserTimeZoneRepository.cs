using System.Data;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Domain.Services;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Changes the time zone of a user and plans the newsletters again.
/// </summary>
internal sealed class UserTimeZoneRepository(HermesDbContext db) : IUserTimeZoneStore
{
    /// <inheritdoc />
    public async ValueTask<bool> TryChangeTimeZoneAsync(
        UserId userId,
        string timeZoneId,
        TimeZoneInfo timeZone,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        DateTime now = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);

        // READ COMMITTED and the same order of locks as for new and changed subscriptions: first the user, then the
        // subscriptions. Changes that were waiting for the lock are planned again below, and later ones read the new time
        // zone. Only a subscription that is created at the same moment may keep the old time zone until it is sent once.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        User? user = await db.Users
            .FromSql($"SELECT * FROM users WHERE Id = {userId.Value} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null)
            return false;

        user.ChangeTimeZone(timeZoneId);

        List<NewsletterSubscription> subscriptions = await db.NewsletterSubscriptions
            .FromSql($"SELECT * FROM news WHERE UserId = {userId.Value} FOR UPDATE")
            .ToListAsync(cancellationToken);
        foreach (NewsletterSubscription subscription in subscriptions)
        {
            // A due newsletter stays planned, so the worker still sends it. Paused ones without a plan get one when they are
            // turned on.
            bool isPlanned = subscription.NextDigestSlotUtc is not null || subscription.IsEnabled;
            if (!isPlanned || subscription.NextDigestSlotUtc <= now
                || subscription.SendOnWeekdays.Count == 0 || subscription.SendAtTimes.Count == 0)
            {
                continue;
            }

            subscription.SetNextDigestSlot(NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
                subscription.SendOnWeekdays, subscription.SendAtTimes, timeZone, now));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
