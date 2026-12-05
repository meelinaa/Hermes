namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;

/// <summary>
/// EF Core database context for Hermes (MySQL): saving with the outbox. Each entity has its mapping in <c>Configurations</c>.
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
        modelBuilder.ApplyConfiguration(new UserConfiguration());
        modelBuilder.ApplyConfiguration(new NewsletterSubscriptionConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationLogConfiguration());
        modelBuilder.ApplyConfiguration(new RefreshTokenConfiguration());
        modelBuilder.ApplyConfiguration(new VerificationMailConfiguration());
        modelBuilder.ApplyConfiguration(new NewsApiUsageConfiguration());
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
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
}
