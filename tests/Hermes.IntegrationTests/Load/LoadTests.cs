using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace Hermes.IntegrationTests.Load;

/// <summary>
/// Load tests with the real API and MySQL. They show how Hermes copes with many requests and many due newsletters at once,
/// and write the measured values to the output of the test. The limits are generous, so other work on the computer does
/// not make them fail. They find large slowdowns, e.g. one query per newsletter instead of one for all.
/// </summary>
[Trait("Integration", "Docker")]
[Trait("Category", "Load")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class LoadTests(MySqlApiFixture fixture, ITestOutputHelper output)
{
    /// <summary>
    /// 50 users load their newsletters 40 times each, all at the same time: 2,000 requests, each with authentication, the
    /// list, and the time zone of the user. None may fail.
    /// </summary>
    [Fact]
    public async Task Api_Should_AnswerManyParallelRequests()
    {
        // Arrange
        const int USERS = 50;
        const int REQUESTS_PER_USER = 40;
        (HttpClient Client, int UserId)[] users = await Task.WhenAll(Enumerable.Range(0, USERS).Select(_ => CreateUserWithNewslettersAsync(3)));
        ConcurrentBag<double> durations = [];
        int failures = 0;

        // Act
        Stopwatch total = Stopwatch.StartNew();
        await Task.WhenAll(users.Select(async user =>
        {
            for (int request = 0; request < REQUESTS_PER_USER; request++)
            {
                long start = Stopwatch.GetTimestamp();
                using HttpResponseMessage response = await user.Client.GetAsync($"/api/v1/users/{user.UserId}/newsletter-subscriptions?page=1&pageSize=20");
                durations.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                if (response.StatusCode != HttpStatusCode.OK)
                    Interlocked.Increment(ref failures);
            }
        }));
        total.Stop();

        // Assert
        double[] sorted = [.. durations.Order()];
        double Percentile(double share) => sorted[(int)Math.Ceiling(share * sorted.Length) - 1];
        output.WriteLine(
            $"{sorted.Length} requests of {USERS} parallel users in {total.Elapsed.TotalSeconds:0.0} s ({sorted.Length / total.Elapsed.TotalSeconds:0} per second): "
            + $"median {Percentile(0.5):0} ms, p95 {Percentile(0.95):0} ms, p99 {Percentile(0.99):0} ms, slowest {sorted[^1]:0} ms");
        Assert.Equal(0, failures);
        Assert.Equal(USERS * REQUESTS_PER_USER, sorted.Length);
        Assert.True(Percentile(0.95) < 2_000, $"p95 is {Percentile(0.95):0} ms.");
    }

    /// <summary>
    /// 2,000 newsletters of 200 users are due in the same minute. The scheduler must queue each of them exactly once, and in
    /// one run of a few seconds, because it runs every minute.
    /// </summary>
    [Fact]
    public async Task Scheduler_Should_QueueManyDueNewslettersOnceAndQuickly()
    {
        // Arrange
        const int USERS = 200;
        const int NEWSLETTERS_PER_USER = 10;
        DateTime now = DateTime.UtcNow;
        DateTime slot = new(now.Ticks - (now.Ticks % TimeSpan.TicksPerMinute), DateTimeKind.Utc);
        HashSet<NewsletterId> due = await CreateDueNewslettersAsync(USERS, NEWSLETTERS_PER_USER, slot);
        CountingJobs jobs = new();
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        INewsletterSchedulerStore store = scope.ServiceProvider.GetRequiredService<INewsletterSchedulerStore>();
        NewsletterSchedulerService scheduler = new(
            new NewsletterScheduleService(store),
            store,
            jobs,
            NullLogger<NewsletterSchedulerService>.Instance,
            Options.Create(new NewsletterOptions()),
            TimeProvider.System);

        // Act
        Stopwatch watch = Stopwatch.StartNew();
        await scheduler.RunAsync();
        watch.Stop();

        // Assert: older tests may have left due newsletters, which are not counted.
        List<NewsletterId> queued = [.. jobs.Queued.Where(due.Contains)];
        output.WriteLine($"{queued.Count} due newsletters queued in {watch.Elapsed.TotalMilliseconds:0} ms.");
        Assert.Equal(USERS * NEWSLETTERS_PER_USER, queued.Count);
        Assert.Equal(queued.Count, queued.Distinct().Count());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"The run took {watch.Elapsed.TotalSeconds:0.0} s.");
    }

    private async Task<(HttpClient Client, int UserId)> CreateUserWithNewslettersAsync(int newsletters)
    {
        HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        for (int i = 0; i < newsletters; i++)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/v1/users/{userId}/newsletter-subscriptions",
                new { keywords = new[] { $"thema{i}" }, sendOnWeekdays = new[] { "Monday" }, sendAtTimes = new[] { "08:00:00" }, isEnabled = false });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        return (client, userId);
    }

    /// <summary>
    /// Saves verified users with active newsletters that are due in this slot, directly in the database, because the API
    /// would plan them for later.
    /// </summary>
    private async Task<HashSet<NewsletterId>> CreateDueNewslettersAsync(int users, int newslettersPerUser, DateTime slot)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        List<User> owners =
        [
            .. Enumerable.Range(0, users).Select(_ => new User
            {
                Name = "Last",
                Email = $"load-{Guid.NewGuid():N}@test.local",
                PasswordHash = "hash",
                IsEmailVerified = true,
            })
        ];
        db.Users.AddRange(owners);
        await db.SaveChangesAsync();

        List<NewsletterSubscription> newsletters = [];
        foreach (User owner in owners)
        {
            for (int i = 0; i < newslettersPerUser; i++)
            {
                NewsletterSubscription news = NewsletterSubscription.CreateForUser(owner.Id);
                news.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(8, 0)]));
                news.SetNextDigestSlot(slot);
                newsletters.Add(news);
            }
        }

        db.NewsletterSubscriptions.AddRange(newsletters);
        await db.SaveChangesAsync();
        return [.. newsletters.Select(news => news.Id)];
    }

    /// <summary>Counts the queued jobs instead of starting them.</summary>
    private sealed class CountingJobs : INewsDigestJobService
    {
        public ConcurrentQueue<NewsletterId> Queued { get; } = new();

        public string? EnqueueSendNewsDigest(UserId userId, NewsletterId newsId, DateTime digestSlotStartUtc)
        {
            Queued.Enqueue(newsId);
            return "job";
        }
    }
}
