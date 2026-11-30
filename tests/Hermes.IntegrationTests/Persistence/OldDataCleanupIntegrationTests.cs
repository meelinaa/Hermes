using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Persistence;

/// <summary>
/// Tests on MySQL which old data is deleted. All times are in the past, so this does not affect the data of other tests.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class OldDataCleanupIntegrationTests(MySqlApiFixture fixture)
{
    private static readonly DateTime _now = new(2020, 6, 1, 3, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Tests that tokens are only deleted once their whole session has ended. Until then, they are needed to notice if
    /// somebody uses a replaced token again (M6). Old tokens without the end of their session can be deleted when they
    /// expire. Deleting a token also works if an older one refers to it.
    /// </summary>
    [Fact]
    public async Task Only_tokens_of_ended_sessions_are_deleted()
    {
        // Arrange
        UserId userId = await RegisterAsync();
        RefreshToken CreateToken(string name, DateTime expiresAt, DateTime? sessionEnd) =>
            RefreshToken.Create(userId, $"{name}-{userId.Value}", expiresAt, _now.AddDays(-30), sessionEnd);
        RefreshToken replacement = CreateToken("ended-replacement", _now.AddDays(1), _now);
        RefreshToken replaced = CreateToken("ended", _now.AddDays(-1), _now);
        await SaveAsync(replacement, replaced);
        await UseDatabaseAsync(async db =>
        {
            RefreshToken token = await db.RefreshTokens.SingleAsync(entity => entity.Id == replaced.Id);
            token.Revoke(_now.AddDays(-2), replacement.Id);
            return await db.SaveChangesAsync();
        });
        await SaveAsync(
            CreateToken("expired", _now.AddDays(-1), _now.AddSeconds(1)),
            CreateToken("old-expired", _now, null),
            CreateToken("old-valid", _now.AddSeconds(1), null));

        // Act
        int deleted = await UseServiceAsync<IRefreshTokenRepository, int>(store => store.DeleteEndedSessionsAsync(_now));

        // Assert
        Assert.Equal(3, deleted);
        List<string> remaining = await UseDatabaseAsync(db => db.RefreshTokens
            .Where(token => token.UserId == userId)
            .Select(token => token.TokenHash)
            .ToListAsync());
        Assert.Equal([$"expired-{userId.Value}", $"old-valid-{userId.Value}"], remaining.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Tests that the log of deliveries is deleted up to the given time.
    /// </summary>
    [Fact]
    public async Task Only_old_delivery_logs_are_deleted()
    {
        // Arrange
        UserId userId = await RegisterAsync();
        NotificationLog CreateLog(DateTime createdAt) =>
            NotificationLog.Create(userId, DeliveryChannel.Email, createdAt, newsId: null, createdAt);
        NotificationLog old = CreateLog(_now);
        NotificationLog recent = CreateLog(_now.AddSeconds(1));
        await SaveAsync(old, recent);

        // Act
        int deleted = await UseServiceAsync<INotificationLogRepository, int>(store => store.DeleteUpToAsync(_now));

        // Assert
        Assert.Equal(1, deleted);
        Assert.Equal(
            [recent.Id],
            await UseDatabaseAsync(db => db.NotificationLogs.Where(log => log.UserId == userId).Select(log => log.Id).ToListAsync()));
    }

    private async Task<UserId> RegisterAsync()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        return new UserId(userId);
    }

    private Task<int> SaveAsync(params object[] entities) => UseDatabaseAsync(db =>
    {
        db.AddRange(entities);
        return db.SaveChangesAsync();
    });

    private async Task<T> UseDatabaseAsync<T>(Func<HermesDbContext, Task<T>> action)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<HermesDbContext>());
    }

    private async Task<TResult> UseServiceAsync<TService, TResult>(Func<TService, ValueTask<TResult>> action) where TService : notnull
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }
}
