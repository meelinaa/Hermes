using Hermes.Domain.Entities;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Persistence;

/// <summary>
/// Tests which errors of MySQL become exceptions of the domain. Hermes usually finds these problems before it saves
/// anything, but another request can change something in the meantime.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class DatabaseErrorIntegrationTests(MySqlApiFixture fixture)
{
    [Fact]
    public async Task SaveChangesAsync_Should_ThrowEmailAlreadyExists_When_AnotherUserHasTheAddress()
    {
        (_, string email) = await RegisterAsync();

        await Assert.ThrowsAsync<EmailAlreadyExistsException>(() => SaveAsync(User.Create("Erika", Email.Parse(email), "hash")));
    }

    [Fact]
    public async Task SaveChangesAsync_Should_ThrowUserNotFound_When_UserDoesNotExist() =>
        await Assert.ThrowsAsync<UserNotFoundException>(() => SaveAsync(CreateToken(new UserId(int.MaxValue), "hash")));

    /// <summary>
    /// Tests that duplicates in other indexes do not look as if an email address was already in use (K2).
    /// </summary>
    [Fact]
    public async Task SaveChangesAsync_Should_NotChangeOtherErrors()
    {
        (UserId userId, _) = await RegisterAsync();
        string hash = Guid.NewGuid().ToString("N");

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(CreateToken(userId, hash), CreateToken(userId, hash)));
    }

    private static RefreshToken CreateToken(UserId userId, string hash)
    {
        DateTime createdAt = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        return RefreshToken.Create(userId, hash, createdAt.AddDays(1), createdAt, createdAt.AddDays(30));
    }

    private async Task<(UserId UserId, string Email)> RegisterAsync()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        return (new UserId(userId), email);
    }

    private async Task SaveAsync(params object[] entities)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        db.AddRange(entities);
        await db.SaveChangesAsync();
    }
}
