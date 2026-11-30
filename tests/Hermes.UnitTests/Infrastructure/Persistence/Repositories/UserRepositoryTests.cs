using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;
using Hermes.UnitTests.TestHelpers;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Persistence.Repositories;

/// <summary>
/// Tests that <see cref="UserRepository"/> rejects invalid arguments before it uses the database. The integration tests
/// check everything else with MySQL.
/// </summary>
public sealed class UserRepositoryTests : IAsyncDisposable
{
    private readonly HermesDbContext _db = UnconnectedDatabase.Create();

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    [Fact]
    public async Task SetUserAsync_Should_ThrowArgumentNullException_WhenUserIsNull() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => new UserRepository(_db).SetUserAsync(null!).AsTask());

    [Fact]
    public async Task SetUserAsync_Should_ThrowArgumentException_WhenUserIdIsNotZero()
    {
        User user = new() { Id = new UserId(42), Name = "Existing", Email = Email.Parse("existing@test.dev"), PasswordHash = "hash" };

        await Assert.ThrowsAsync<ArgumentException>(() => new UserRepository(_db).SetUserAsync(user).AsTask());
    }

    /// <summary>
    /// Tests that only loaded users can be saved. Otherwise, nothing would be saved, but it would look like it was.
    /// </summary>
    [Fact]
    public async Task TryUpdateUserAsync_Should_ThrowArgumentException_WhenUserWasNotLoaded()
    {
        User user = new() { Id = new UserId(42), Name = "Existing", Email = Email.Parse("existing@test.dev"), PasswordHash = "hash" };

        await Assert.ThrowsAsync<ArgumentException>(() => new UserRepository(_db).TryUpdateUserAsync(user).AsTask());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetUserByIdAsync_Should_ThrowArgumentOutOfRangeException_WhenIdNotPositive(int invalidId) =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => new UserRepository(_db).GetUserByIdAsync(new UserId(invalidId)).AsTask());
}
