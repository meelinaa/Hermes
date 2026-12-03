using System.Text.Json;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Events;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Mappers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox;
using Hermes.Application.Ports.Outbound.Messaging;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;

/// <summary>
/// EF Core database context for Hermes (MySQL): mappings and coordinated save semantics only.
/// </summary>
/// <remarks>The queries are in the repositories.</remarks>
public class HermesDbContext(
    DbContextOptions<HermesDbContext> options,
    IDomainEventDispatcher? dispatcher = null,
    ILogger<HermesDbContext>? logger = null,
    TimeProvider? timeProvider = null) : DbContext(options)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc />
    public DbSet<User> Users { get; set; } = null!;

    /// <inheritdoc />
    public DbSet<NewsletterSubscription> NewsletterSubscriptions { get; set; } = null!;

    /// <inheritdoc />
    public DbSet<NotificationLog> NotificationLogs { get; set; } = null!;

    /// <inheritdoc />
    public DbSet<RefreshToken> RefreshTokens { get; set; } = null!;

    /// <summary>
    /// Recently sent verification mails, used to limit them per user and per address.
    /// </summary>
    public DbSet<VerificationMail> VerificationMails { get; set; } = null!;

    /// <summary>
    /// Daily counters of the requests to the news API.
    /// </summary>
    public DbSet<NewsApiUsage> NewsApiUsage { get; set; } = null!;

    /// <summary>
    /// Transactional outbox messages for reliable, at-least-once domain event dispatching.
    /// </summary>
    public DbSet<OutboxMessage> OutboxMessages { get; set; } = null!;

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(userEntity => userEntity.Id);
            entity.Property(userEntity => userEntity.Id)
                .HasConversion(id => id.Value, val => new UserId(val))
                .ValueGeneratedOnAdd();

            // By default, MySQL treats some different addresses as equal, e.g. with "ss" and "ß". Addresses only have small
            // letters, so an exact comparison is enough.
            entity.Property(userEntity => userEntity.Email)
                .HasConversion(e => e.Value, val => Email.Parse(val))
                .UseCollation("utf8mb4_0900_bin");
            entity.HasIndex(userEntity => userEntity.Email).IsUnique();

            // Changes are only saved if there has been no new password since the user was loaded.
            entity.Property(userEntity => userEntity.PasswordVersion).IsConcurrencyToken();
            entity.Property(userEntity => userEntity.PasswordResetTokenHash).HasMaxLength(64);
            entity.Property(userEntity => userEntity.TimeZoneId).HasMaxLength(UserTimeZone.MAX_ID_LENGTH);

            // Two-factor sign-in. Only UserAuthenticatorRepository changes these columns, and only if AuthenticatorVersion
            // is still the one it read.
            entity.Property(userEntity => userEntity.AuthenticatorSecret).HasMaxLength(128);
            entity.Property(userEntity => userEntity.AuthenticatorPendingSecret).HasMaxLength(128);
            entity.Property(userEntity => userEntity.AuthenticatorRecoveryCodes).HasMaxLength(1000);

            entity.Navigation(e => e.NewsletterSubscriptions).UsePropertyAccessMode(PropertyAccessMode.Field);
            entity.Navigation(e => e.NotificationLogs).UsePropertyAccessMode(PropertyAccessMode.Field);
            entity.Navigation(e => e.RefreshTokens).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<NewsletterSubscription>(entity =>
        {
            entity.ToTable("news");
            entity.HasKey(newsEntity => newsEntity.Id);
            entity.Property(newsEntity => newsEntity.Id)
                .HasConversion(id => id.Value, val => new NewsletterId(val))
                .ValueGeneratedOnAdd();
            entity.Property(newsEntity => newsEntity.UserId).HasConversion(id => id.Value, val => new UserId(val));
            entity.HasIndex(newsEntity => newsEntity.UserId);

            entity.HasOne<User>()
                .WithMany(userEntity => userEntity.NewsletterSubscriptions)
                .HasForeignKey(newsEntity => newsEntity.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(newsEntity => newsEntity.Keywords)
                .HasConversion(
                    keywordValues => keywordValues == null ? null : JsonSerializer.Serialize(keywordValues, (JsonSerializerOptions?)null),
                    serializedKeywords => string.IsNullOrEmpty(serializedKeywords) ? null : JsonSerializer.Deserialize<IReadOnlyList<string>>(serializedKeywords, (JsonSerializerOptions?)null))
                .Metadata.SetValueComparer(CreateNullableReadOnlyListValueComparer<string>());

            entity.Property(newsEntity => newsEntity.Category)
                .HasConversion(
                    categoryValues => categoryValues == null ? null : JsonSerializer.Serialize(categoryValues, HermesJsonOptions._forEnums),
                    serializedCategories => string.IsNullOrEmpty(serializedCategories)
                        ? null
                        : JsonSerializer.Deserialize<IReadOnlyList<NewsCategory>>(serializedCategories, HermesJsonOptions._forEnums))
                .Metadata.SetValueComparer(CreateNullableReadOnlyListValueComparer<NewsCategory>());

            entity.Property(newsEntity => newsEntity.Languages)
                .HasConversion(
                    languageValues => languageValues == null ? null : JsonSerializer.Serialize(languageValues, HermesJsonOptions._forEnums),
                    serializedLanguages => string.IsNullOrEmpty(serializedLanguages)
                        ? null
                        : JsonSerializer.Deserialize<IReadOnlyList<Language>>(serializedLanguages, HermesJsonOptions._forEnums))
                .Metadata.SetValueComparer(CreateNullableReadOnlyListValueComparer<Language>());

            entity.Property(newsEntity => newsEntity.Countries)
                .HasConversion(
                    countryValues => countryValues == null ? null : JsonSerializer.Serialize(countryValues, HermesJsonOptions._forEnums),
                    serializedCountries => string.IsNullOrEmpty(serializedCountries)
                        ? null
                        : JsonSerializer.Deserialize<IReadOnlyList<Country>>(serializedCountries, HermesJsonOptions._forEnums))
                .Metadata.SetValueComparer(CreateNullableReadOnlyListValueComparer<Country>());

            entity.Property(newsEntity => newsEntity.SendOnWeekdays)
                .HasConversion(
                    weekdayValues => JsonSerializer.Serialize(weekdayValues ?? new List<Weekdays>(), HermesJsonOptions._forEnums),
                    serializedWeekdays => string.IsNullOrWhiteSpace(serializedWeekdays)
                        ? Array.Empty<Weekdays>()
                        : JsonSerializer.Deserialize<IReadOnlyList<Weekdays>>(serializedWeekdays, HermesJsonOptions._forEnums) ?? Array.Empty<Weekdays>())
                .Metadata.SetValueComparer(CreateNonNullReadOnlyListValueComparer<Weekdays>());

            entity.Property(newsEntity => newsEntity.SendAtTimes)
                .HasConversion(
                    sendAtTimes => JsonSerializer.Serialize(sendAtTimes ?? new List<TimeOnly>(), (JsonSerializerOptions?)null),
                    serializedSendAtTimes => string.IsNullOrWhiteSpace(serializedSendAtTimes)
                        ? Array.Empty<TimeOnly>()
                        : JsonSerializer.Deserialize<IReadOnlyList<TimeOnly>>(serializedSendAtTimes, (JsonSerializerOptions?)null) ?? Array.Empty<TimeOnly>())
                .Metadata.SetValueComparer(CreateNonNullReadOnlyListValueComparer<TimeOnly>());

            entity.Property(newsEntity => newsEntity.NextDigestSlotUtc);
            entity.HasIndex(newsEntity => newsEntity.NextDigestSlotUtc);
            entity.Property(newsEntity => newsEntity.IsEnabled).HasDefaultValue(true);
        });

        modelBuilder.Entity<NotificationLog>(entity =>
        {
            entity.ToTable("notification_logs");
            entity.HasKey(notificationLog => notificationLog.Id);

            entity.HasOne<User>()
                .WithMany(userEntity => userEntity.NotificationLogs)
                .HasForeignKey(notificationLog => notificationLog.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(notificationLog => notificationLog.UserId).HasConversion(id => id.Value, val => new UserId(val));
            entity.Property(notificationLog => notificationLog.NewsId).HasConversion(id => id.HasValue ? id.Value.Value : (int?)null, val => val.HasValue ? new NewsletterId(val.Value) : (NewsletterId?)null);
            entity.Property(notificationLog => notificationLog.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(notificationLog => notificationLog.Channel).HasConversion<string>().HasMaxLength(32);
            entity.Property(notificationLog => notificationLog.ScheduledSlotUtc);
            entity.Property(notificationLog => notificationLog.CreatedAtUtc);

            entity.HasIndex(
                    notificationLog => new { notificationLog.UserId, notificationLog.NewsId, notificationLog.Channel, notificationLog.ScheduledSlotUtc })
                .IsUnique()
                .HasDatabaseName("UX_notification_logs_slot_reservation");

            entity.HasIndex(
                    notificationLog => new { notificationLog.UserId, notificationLog.NewsId, notificationLog.Channel, notificationLog.Status, notificationLog.SentAt })
                .HasDatabaseName("IX_notification_logs_dedupe_window");
            entity.HasIndex(
                    notificationLog => new { notificationLog.Status, notificationLog.NextRetryAt, notificationLog.Id })
                .HasDatabaseName("IX_notification_logs_pending_retry");
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("refresh_tokens");
            entity.HasKey(refreshToken => refreshToken.Id);
            entity.HasIndex(refreshToken => refreshToken.TokenHash).IsUnique();
            entity.HasIndex(refreshToken => refreshToken.UserId);

            entity.HasOne(refreshToken => refreshToken.User)
                .WithMany(userEntity => userEntity.RefreshTokens)
                .HasForeignKey(refreshToken => refreshToken.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(refreshToken => refreshToken.UserId).HasConversion(id => id.Value, val => new UserId(val));

            entity.HasOne(refreshToken => refreshToken.ReplacedByToken)
                .WithMany()
                .HasForeignKey(refreshToken => refreshToken.ReplacedByTokenId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<VerificationMail>(entity =>
        {
            // No foreign key to users: the records must survive deleting the account (see VerificationMail).
            entity.ToTable("verification_mails");
            entity.HasKey(mail => mail.Id);
            entity.Property(mail => mail.UserId).HasConversion(id => id.Value, val => new UserId(val));
            entity.Property(mail => mail.RecipientHash).HasMaxLength(64);

            // Each kind has its own limits, so the limit queries start with it.
            entity.HasIndex(mail => new { mail.Kind, mail.UserId, mail.SentAtUtc })
                .HasDatabaseName("IX_verification_mails_user");
            entity.HasIndex(mail => new { mail.Kind, mail.RecipientHash, mail.SentAtUtc })
                .HasDatabaseName("IX_verification_mails_recipient");
            entity.HasIndex(mail => mail.SentAtUtc)
                .HasDatabaseName("IX_verification_mails_cleanup");
        });

        modelBuilder.Entity<NewsApiUsage>(entity =>
        {
            entity.ToTable("news_api_usage");
            entity.HasKey(usage => new { usage.Day, usage.Scope });
            entity.Property(usage => usage.Scope).HasMaxLength(32);
        });

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.ToTable("outbox_messages");
            entity.HasKey(outboxMessage => outboxMessage.Id);
            entity.Property(outboxMessage => outboxMessage.Type).HasMaxLength(256).IsRequired();
            entity.Property(outboxMessage => outboxMessage.Content).IsRequired();
            entity.Property(outboxMessage => outboxMessage.CreatedAtUtc).IsRequired();
            entity.Property(outboxMessage => outboxMessage.ProcessedAtUtc);
            entity.Property(outboxMessage => outboxMessage.Error);
            entity.Property(outboxMessage => outboxMessage.RetryCount).HasDefaultValue(0);

            entity.HasIndex(outboxMessage => new { outboxMessage.ProcessedAtUtc, outboxMessage.CreatedAtUtc })
                .HasDatabaseName("IX_outbox_messages_pending");
        });
    }

    /// <summary>
    /// Saves all changes. New domain events are stored as outbox messages in the same transaction, so they cannot get lost.
    /// Afterwards, they are handled right away if possible. Otherwise, the worker handles them.
    /// </summary>
    /// <param name="acceptAllChangesOnSuccess">Whether the change tracker accepts all changes after they have been saved.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of saved entities, without the outbox messages.</returns>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        AggregateRoot[] aggregates =
        [
            .. ChangeTracker.Entries<AggregateRoot>()
                .Select(entry => entry.Entity)
                .Where(aggregate => aggregate.DomainEvents.Count > 0),
        ];
        if (aggregates.Length == 0)
            return await SaveEntitiesAsync(acceptAllChangesOnSuccess, cancellationToken);

        bool hasOuterTransaction = Database.CurrentTransaction is not null;
        await using IDbContextTransaction? transaction = hasOuterTransaction
            ? null
            : await Database.BeginTransactionAsync(cancellationToken);

        // New users only get their ID when they are saved, so the messages are saved afterwards.
        int result = await SaveEntitiesAsync(acceptAllChangesOnSuccess, cancellationToken);
        (IDomainEvent Event, OutboxMessage Message)[] events =
        [
            .. aggregates.SelectMany(aggregate => aggregate.DomainEvents.Select(domainEvent => CreateMessage(domainEvent, aggregate))),
        ];
        OutboxMessages.AddRange(events.Select(item => item.Message));
        await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        // Not earlier, because the events are still needed if saving fails and is repeated.
        foreach (AggregateRoot aggregate in aggregates)
            aggregate.ClearDomainEvents();

        // While the caller's transaction is open, the changes could still be undone. The worker handles these events later.
        if (dispatcher is not null && !hasOuterTransaction)
            await HandleEventsAsync(dispatcher, events);

        return result;
    }

    private async Task<int> SaveEntitiesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken)
    {
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch (DbUpdateException exception) when (MySqlDbUpdateExceptionMapper.Map(exception) is { } domainException)
        {
            throw domainException;
        }
    }

    private (IDomainEvent Event, OutboxMessage Message) CreateMessage(IDomainEvent domainEvent, AggregateRoot aggregate)
    {
        IDomainEvent savedEvent = (domainEvent, aggregate) switch
        {
            (UserRegisteredEvent registered, User user) => registered with { UserId = user.Id },
            (UserEmailChangedEvent changed, User user) => changed with { UserId = user.Id },
            _ => domainEvent,
        };
        (string typeName, string content) = JsonDomainEventSerializer.Serialize(savedEvent);
        return (savedEvent, OutboxMessage.Create(typeName, content, _timeProvider.GetUtcNow().UtcDateTime));
    }

    /// <summary>
    /// Handles events whose changes have already been saved. So problems here must not look as if saving had failed, not
    /// even if the request has been canceled. The worker tries again.
    /// </summary>
    private async Task HandleEventsAsync(IDomainEventDispatcher eventDispatcher, (IDomainEvent Event, OutboxMessage Message)[] events)
    {
        foreach ((IDomainEvent domainEvent, OutboxMessage message) in events)
        {
            try
            {
                await eventDispatcher.DispatchAsync(domainEvent, CancellationToken.None);
                message.MarkProcessed(_timeProvider.GetUtcNow().UtcDateTime);
            }
            catch (Exception exception)
            {
                logger?.LogWarning(exception, "The event {EventType} could not be handled right away. The worker will try again.", message.Type);
                message.MarkFailed(exception.Message);
            }
        }

        try
        {
            // Without the first parameter, the base class would call the override above again.
            await base.SaveChangesAsync(acceptAllChangesOnSuccess: true, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger?.LogWarning(exception, "The result of handling events could not be saved. The worker will handle them again.");
        }
    }

    /// <summary>
    /// Creates a value comparer for nullable read-only collections serialized to/from JSON.
    /// Performs element-by-element sequence equality, combined hash calculation, and deep snapshot copies for change tracking.
    /// </summary>
    /// <typeparam name="T">The element type of the collection.</typeparam>
    /// <returns>A configured <see cref="ValueComparer{T}"/> for nullable read-only lists.</returns>
    private static ValueComparer<IReadOnlyList<T>?> CreateNullableReadOnlyListValueComparer<T>()
    {
        return new ValueComparer<IReadOnlyList<T>?>(
            (c1, c2) => c1 == null && c2 == null || (c1 != null && c2 != null && c1.SequenceEqual(c2)),
            c => c == null ? 0 : c.Aggregate(0, (a, v) => HashCode.Combine(a, v == null ? 0 : v.GetHashCode())),
            c => c == null ? null : c.ToList().AsReadOnly());
    }

    /// <summary>
    /// Creates a value comparer for non-nullable read-only collections serialized to/from JSON.
    /// Performs element-by-element sequence equality, combined hash calculation, and deep snapshot copies for change tracking.
    /// </summary>
    /// <typeparam name="T">The element type of the collection.</typeparam>
    /// <returns>A configured <see cref="ValueComparer{T}"/> for non-nullable read-only lists.</returns>
    private static ValueComparer<IReadOnlyList<T>> CreateNonNullReadOnlyListValueComparer<T>()
    {
        return new ValueComparer<IReadOnlyList<T>>(
            (c1, c2) => c1 == null && c2 == null || (c1 != null && c2 != null && c1.SequenceEqual(c2)),
            c => c == null ? 0 : c.Aggregate(0, (a, v) => HashCode.Combine(a, v == null ? 0 : v.GetHashCode())),
            c => c == null ? Array.Empty<T>() : c.ToList().AsReadOnly());
    }
}
