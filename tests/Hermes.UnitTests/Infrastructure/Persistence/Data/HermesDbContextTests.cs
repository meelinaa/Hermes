using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Persistence.Data;

public sealed class HermesDbContextTests
{
    private static HermesDbContext CreateInMemoryContext()
    {
        DbContextOptions<HermesDbContext> options = new DbContextOptionsBuilder<HermesDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new HermesDbContext(options);
    }

    private static async Task<User> SeedUserAsync(HermesDbContext ctx)
    {
        User seededUser = new()
        {
            Id = new UserId(Random.Shared.Next(1, 10000)),
            Name = "Tester",
            Email = Email.Parse("db@test.example"),
            PasswordHash = "$2a$placeholder",
        };
        ctx.Users.Add(seededUser);
        await ctx.SaveChangesAsync().ConfigureAwait(false);
        return seededUser;
    }

    [Fact]
    public async Task UpdateUserAsync_Should_ClearIsEmailVerified_WhenEmailChanges()
    {
        await using HermesDbContext ctx = CreateInMemoryContext();
        var users = new UserRepository(ctx);
        User user = await SeedUserAsync(ctx);
        user.IsEmailVerified = true;
        await ctx.SaveChangesAsync();

        User patch = new()
        {
            Id = user.Id,
            Name = user.Name,
            Email = Email.Parse("new-email@test.example"),
            PasswordHash = null!,
        };

        await users.UpdateUserAsync(patch, CancellationToken.None);

        User? reloaded = await ctx.Users.AsNoTracking().FirstOrDefaultAsync(userEntity => userEntity.Id == user.Id);
        Assert.NotNull(reloaded);
        Assert.Equal("new-email@test.example", reloaded!.Email);
        Assert.False(reloaded.IsEmailVerified);
    }
}

