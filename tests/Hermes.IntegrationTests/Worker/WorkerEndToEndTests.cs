using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hangfire.MySql;
using Hangfire.States;
using Hangfire.Storage;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Events;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Hermes.Worker.Filters.Hangfire;
using Hermes.Worker.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;
using MySqlConnector;

namespace Hermes.IntegrationTests.Worker;

/// <summary>
/// End-to-end tests with the real API and worker, which only share the database, as in production. The worker delivers its
/// mails over SMTP to MailHog. Only the network access of the news API client is replaced.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(WorkerCollection))]
public sealed class WorkerEndToEndTests(WorkerContainersFixture containers) : IAsyncLifetime
{
    private const string NEWSLETTER_SUBJECT = "Hermes Newsletter";
    private const string VERIFICATION_SUBJECT = "Hermes — Konto-Verifizierung";

    private readonly FakeNewsApi _newsApi = new();
    private string _connectionString = null!;
    private HermesApiWebApplicationFactory _api = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await containers.CreateDatabaseAsync();
        _api = new HermesApiWebApplicationFactory(_connectionString);
        _client = _api.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
        _newsApi.Dispose();

        // Otherwise about 50 idle connections per test stay open for three minutes, and MySQL only allows 151.
        await MySqlConnection.ClearAllPoolsAsync();
    }

    /// <summary>
    /// Tests the whole path from registration to the newsletter. The API queues the verification mail, the worker sends it,
    /// and its code verifies the address. Once the slot is due, the worker sends the newsletter and plans the next slot.
    /// </summary>
    [Fact]
    public async Task Worker_Should_DeliverNewsletter_When_NewUserVerifiesAddressAndSubscribes()
    {
        // Act 1: register and verify the address with the code from the mail
        (int id, string email) = await AuthIntegrationFlows.RegisterUserAsync(_client);
        await using WorkerTestHost worker = CreateWorker();
        await worker.StartAsync();
        MimeMessage verificationMail = await WaitForMailAsync(worker, email, VERIFICATION_SUBJECT);
        string code = Regex.Match(verificationMail.HtmlBody ?? string.Empty, @">\s*(\d{6})\s*<").Groups[1].Value;
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(_client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        using HttpResponseMessage verified = await PostAsync(
            $"/api/v1/users/{id}/email-verifications/confirmations", token, new { userId = id, code = int.Parse(code) });
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);

        // Act 2: subscribe and wait for the newsletter
        (NewsletterId newsId, DateTime slotUtc) = await CreateDueSubscriptionAsync(id, token);
        worker.TriggerRecurringJob(RecurringJobHostExtensions.NEWSLETTER_SCHEDULER_ID);
        MimeMessage newsletter = await WaitForMailAsync(worker, email, NEWSLETTER_SUBJECT);

        // Assert
        Assert.StartsWith($"Hermes Newsletter (#{newsId.Value})", newsletter.Subject);
        Assert.Contains(FakeNewsApi.ARTICLE_TITLE, WebUtility.HtmlDecode(newsletter.HtmlBody));
        await AssertDeliveredOnceAsync(worker, email, newsId, slotUtc);
    }

    /// <summary>
    /// Tests that two workers send only one newsletter when the same slot was queued three times. The other two jobs must be
    /// skipped while the first is still sending, not just after it has finished. They must not use the news API quota either.
    /// </summary>
    [Fact]
    public async Task Workers_Should_DeliverExactlyOneNewsletter_When_SameSlotIsQueuedThreeTimes()
    {
        // Arrange: without a running worker, every scheduler run queues the due slot again
        (UserId userId, string email, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, DateTime slotUtc) = await CreateDueSubscriptionAsync(userId.Value, token);
        await using WorkerTestHost firstWorker = CreateWorker();
        await using WorkerTestHost secondWorker = CreateWorker();
        for (int i = 0; i < 3; i++)
            await firstWorker.RunSchedulerAsync();

        List<string> jobIds = firstWorker.GetQueuedJobs(nameof(NotificationJobService.SendNewsDigestAsync), userId);
        Assert.Equal(3, jobIds.Count);

        // Act 1: one job waits for the news API; the other two must finish without sending anything
        TaskCompletionSource newsApiAnswer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _newsApi.Release = newsApiAnswer.Task;
        await firstWorker.StartAsync();
        await secondWorker.StartAsync();
        await WaitUntilAsync(firstWorker, "two skipped jobs", () => CountSucceeded(firstWorker, jobIds) == 2 && _newsApi.RequestCount == 1);
        Assert.Equal(2, firstWorker.GetWorkerCount());
        Assert.Empty(await GetMailsAsync(email, NEWSLETTER_SUBJECT));

        // Act 2: let the first job finish
        newsApiAnswer.SetResult();
        await WaitUntilAsync(firstWorker, "all jobs", () => CountSucceeded(firstWorker, jobIds) == 3);

        // Assert: only one request, which counts towards the limit that the worker shares with the API
        Assert.Equal(1, _newsApi.RequestCount);
        await AssertDeliveredOnceAsync(firstWorker, email, newsId, slotUtc);
        await using HermesDbContext db = CreateDbContext();
        NewsApiUsage usage = Assert.Single(await db.NewsApiUsage.AsNoTracking().ToListAsync());
        Assert.Equal(("total", 1), (usage.Scope, usage.Requests));
    }

    /// <summary>
    /// Tests that a failed delivery is repeated (H3). Hangfire schedules another attempt in the same queue (L28), which sends
    /// exactly one newsletter and completes the same log entry.
    /// </summary>
    [Fact]
    public async Task Worker_Should_DeliverExactlyOneNewsletter_When_FirstAttemptFails()
    {
        // Arrange
        (UserId userId, string email, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, DateTime slotUtc) = await CreateDueSubscriptionAsync(userId.Value, token);
        await using WorkerTestHost worker = CreateWorker();
        await worker.RunSchedulerAsync();
        string jobId = Assert.Single(worker.GetQueuedJobs(nameof(NotificationJobService.SendNewsDigestAsync), userId));

        // Act 1: the first attempt fails, and Hangfire schedules the next one
        _newsApi.IsFailing = true;
        await worker.StartAsync();
        await WaitUntilAsync(worker, "a scheduled retry", () => worker.GetJobState(jobId) == ScheduledState.StateName);
        NotificationLog failed = Assert.Single(await GetLogsAsync(newsId));
        Assert.Equal((NotificationStatus.Failed, 1), (failed.Status, failed.RetryCount));
        Assert.Empty(await GetMailsAsync(email, NEWSLETTER_SUBJECT));

        // Act 2: the news API works again; start the next attempt without waiting for its delay
        _newsApi.IsFailing = false;
        worker.Requeue(jobId);
        await WaitUntilAsync(worker, "the retry", () => worker.GetJobState(jobId) == SucceededState.StateName);

        // Assert
        Assert.Equal(2, _newsApi.RequestCount);
        await AssertDeliveredOnceAsync(worker, email, newsId, slotUtc);
        Assert.Equal(failed.Id, Assert.Single(await GetLogsAsync(newsId)).Id);
        Assert.Equal([NewsletterQueueFilter.QUEUE_NAME, NewsletterQueueFilter.QUEUE_NAME], worker.GetQueueHistory(jobId));
    }

    /// <summary>
    /// Tests that verification mails arrive quickly (L28). The first one must not wait for slow newsletters, which used to
    /// occupy all threads. After it, the worker has just checked for new jobs, so the second one has to wait as long as
    /// possible for the next check. This used to take 15 seconds.
    /// </summary>
    [Fact]
    public async Task VerificationMail_Should_ArriveQuickly_When_NewslettersAreSlow()
    {
        // Arrange: more newsletters than threads, and the news API does not respond
        _newsApi.Release = new TaskCompletionSource().Task;
        for (int user = 0; user < 3; user++)
        {
            (UserId userId, _, string token) = await RegisterVerifiedUserAsync();
            for (int i = 0; i < NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER; i++)
                await CreateDueSubscriptionAsync(userId.Value, token);
        }

        await using WorkerTestHost worker = CreateWorker();
        await worker.RunSchedulerAsync();
        await worker.StartAsync();
        await WaitUntilAsync(worker, "the newsletters", () =>
            worker.GetThreadCount(NewsletterQueueFilter.QUEUE_NAME) is > 0 and int threads && _newsApi.RequestCount == threads);
        int requests = _newsApi.RequestCount;

        // Act
        TimeSpan firstWait = await MeasureVerificationMailAsync();
        TimeSpan secondWait = await MeasureVerificationMailAsync();

        // Assert
        Assert.InRange(firstWait, TimeSpan.Zero, TimeSpan.FromSeconds(8));
        Assert.InRange(secondWait, TimeSpan.Zero, TimeSpan.FromSeconds(8));
        Assert.Equal(requests, _newsApi.RequestCount);

        async Task<TimeSpan> MeasureVerificationMailAsync()
        {
            Stopwatch waitTime = Stopwatch.StartNew();
            (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(_client);
            await WaitForMailAsync(worker, email, VERIFICATION_SUBJECT);
            return waitTime.Elapsed;
        }
    }

    /// <summary>
    /// Tests newsletters in demo mode (M24). Without an API key, the worker sends a newsletter that is marked in the subject
    /// and in each article. It does not use the news API or its daily limit.
    /// </summary>
    [Fact]
    public async Task Worker_Should_DeliverMarkedNewsletter_When_DemoModeIsOn()
    {
        // Arrange
        (UserId userId, string email, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, _) = await CreateDueSubscriptionAsync(userId.Value, token);
        await using WorkerTestHost worker = CreateWorker(demoMode: true);

        // Act
        await worker.StartAsync();
        worker.TriggerRecurringJob(RecurringJobHostExtensions.NEWSLETTER_SCHEDULER_ID);
        MimeMessage newsletter = await WaitForMailAsync(worker, email, $"[Demo] {NEWSLETTER_SUBJECT} (#{newsId.Value})");

        // Assert
        string html = WebUtility.HtmlDecode(newsletter.HtmlBody) ?? string.Empty;
        Assert.Equal(5, Regex.Count(html, @">\s*Demo: .+ zum Thema „worker“\s*</h2>"));
        Assert.Equal(5, Regex.Count(html, ">Demo</span>"));
        Assert.Equal(5, Regex.Count(html, "Dieser Artikel ist erfunden"));
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("Weiterlesen", html);
        Assert.Empty(await GetMailsAsync(email, NEWSLETTER_SUBJECT));

        Assert.Equal(0, _newsApi.RequestCount);
        await using HermesDbContext db = CreateDbContext();
        Assert.Empty(await db.NewsApiUsage.AsNoTracking().ToListAsync());
    }

    /// <summary>
    /// Tests that the worker can load every recurring job and that each of them does its work.
    /// </summary>
    [Fact]
    public async Task RecurringJobs_Should_DoTheirWork_When_Triggered()
    {
        // Arrange 1: a due newsletter
        (UserId userId, string email, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, DateTime slotUtc) = await CreateDueSubscriptionAsync(userId.Value, token);

        // Arrange 2: the API stopped after saving a registration, before it could queue the verification mail
        (int newId, string newEmail) = await AuthIntegrationFlows.RegisterUserAsync(_client);
        await using WorkerTestHost worker = CreateWorker();
        worker.DeleteJob(Assert.Single(worker.GetQueuedJobs(nameof(NotificationJobService.SendVerificationMailAsync), new UserId(newId))));

        await using HermesDbContext db = CreateDbContext();
        OutboxMessage message = await db.OutboxMessages.AsNoTracking().OrderByDescending(m => m.CreatedAtUtc).FirstAsync();
        Assert.Contains(nameof(UserRegisteredEvent), message.Type);
        await db.OutboxMessages.Where(m => m.Id == message.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.ProcessedAtUtc, (DateTime?)null)
                .SetProperty(m => m.CreatedAtUtc, DateTime.UtcNow.AddMinutes(-1)));

        // Arrange 3: a delivery that stopped ten minutes ago, an outdated entry for the verification mail limit, an old
        // message that has been processed, an old log entry, and the token of a session that has ended
        NotificationLog stoppedDelivery = NotificationLog.Create(
            userId, DeliveryChannel.Email, slotUtc.AddDays(-1), newsId, DateTime.UtcNow.AddMinutes(-10));
        VerificationMail outdatedMail = VerificationMail.Create(userId, Email.Parse("old@example.test"), DateTime.UtcNow.AddHours(-25));
        OutboxMessage oldMessage = OutboxMessage.Create(nameof(UserRegisteredEvent), "{}", DateTime.UtcNow.AddDays(-8));
        oldMessage.MarkProcessed(DateTime.UtcNow.AddDays(-8));
        NotificationLog oldDelivery = NotificationLog.Create(
            userId, DeliveryChannel.Email, slotUtc.AddDays(-91), newsId, DateTime.UtcNow.AddDays(-91));
        oldDelivery.MarkAsSent(DateTime.UtcNow.AddDays(-91));
        RefreshToken oldToken = RefreshToken.Create(
            userId, "old-token", DateTime.UtcNow.AddDays(-20), DateTime.UtcNow.AddDays(-40), DateTime.UtcNow.AddMinutes(-1));
        db.AddRange(stoppedDelivery, outdatedMail, oldMessage, oldDelivery, oldToken);
        await db.SaveChangesAsync();

        // Arrange 4: the scheduler still has its former name, as in the database of an older version (L10)
        worker.AddFormerScheduler("newsletter-scheduler-hourly");

        // Act
        await worker.StartAsync();
        List<RecurringJobDto> jobs = worker.GetRecurringJobs();
        Assert.Equal(
            [
                "newsletter-scheduler", "old-data-cleanup", "outbox-cleanup", "outbox-message-processor",
                "stale-notification-reaper", "verification-mail-cleanup"
            ],
            jobs.Select(job => job.Id).Order());
        Assert.All(jobs, job => Assert.Null(job.LoadException));
        foreach (RecurringJobDto job in jobs)
            worker.TriggerRecurringJob(job.Id);

        // Assert
        await WaitUntilAsync(worker, "all recurring jobs", () => worker.GetRecurringJobs().All(job => job.LastJobState == SucceededState.StateName));
        await WaitForMailAsync(worker, newEmail, VERIFICATION_SUBJECT);
        await WaitForMailAsync(worker, email, NEWSLETTER_SUBJECT);
        Assert.Equal(
            NotificationStatus.Failed,
            (await db.NotificationLogs.AsNoTracking().SingleAsync(log => log.Id == stoppedDelivery.Id)).Status);
        Assert.False(await db.VerificationMails.AnyAsync(mail => mail.Id == outdatedMail.Id));
        Assert.False(await db.OutboxMessages.AnyAsync(m => m.Id == oldMessage.Id));
        Assert.False(await db.NotificationLogs.AnyAsync(log => log.Id == oldDelivery.Id));
        Assert.False(await db.RefreshTokens.AnyAsync(refreshToken => refreshToken.Id == oldToken.Id));
    }

    /// <summary>
    /// Tests that the worker skips a queued newsletter if its subscription or user has been deleted in the meantime (L8).
    /// Previously, the job failed and was repeated three times.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Worker_Should_SkipNewsletter_When_SubscriptionOrUserWasDeleted(bool deleteUser)
    {
        // Arrange
        (UserId userId, string email, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, _) = await CreateDueSubscriptionAsync(userId.Value, token);
        await using WorkerTestHost worker = CreateWorker();
        await worker.RunSchedulerAsync();
        string jobId = Assert.Single(worker.GetQueuedJobs(nameof(NotificationJobService.SendNewsDigestAsync), userId));
        using HttpResponseMessage deleted = deleteUser
            ? await AuthIntegrationFlows.DeleteUserAsync(_client, userId.Value, token)
            : await SendAsync(HttpMethod.Delete, $"/api/v1/users/{userId.Value}/newsletter-subscriptions/{newsId.Value}", token, body: null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        // Act
        await worker.StartAsync();
        await WaitUntilAsync(worker, "the job", () => worker.GetJobState(jobId) is not ("Enqueued" or "Processing"));

        // Assert
        Assert.Equal((SucceededState.StateName, ""), (worker.GetJobState(jobId), worker.GetFailureReason(jobId)));
        Assert.Empty(await GetMailsAsync(email, NEWSLETTER_SUBJECT));
        Assert.Equal(0, _newsApi.RequestCount);
        Assert.Empty(await GetLogsAsync(newsId));
    }

    /// <summary>
    /// Tests that a newsletter for which no more requests to the news API are possible today appears as failed in Hangfire
    /// (L18) but is not repeated. Previously, Hangfire showed it as successful.
    /// </summary>
    [Fact]
    public async Task Worker_Should_FailJobWithoutRetry_When_DailyLimitIsReached()
    {
        // Arrange
        (UserId userId, string email, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, DateTime slotUtc) = await CreateDueSubscriptionAsync(userId.Value, token);
        await using (HermesDbContext db = CreateDbContext())
        {
            DateTime now = DateTime.UtcNow;
            foreach (DateOnly day in new[] { DateOnly.FromDateTime(now), DateOnly.FromDateTime(now.AddMinutes(5)) }.Distinct())
                await db.Database.ExecuteSqlAsync($"INSERT INTO news_api_usage (Day, Scope, Requests) VALUES ({day}, 'total', 100)");
        }

        await using WorkerTestHost worker = CreateWorker();
        await worker.RunSchedulerAsync();
        string jobId = Assert.Single(worker.GetQueuedJobs(nameof(NotificationJobService.SendNewsDigestAsync), userId));

        // Act
        await worker.StartAsync();
        await WaitUntilAsync(worker, "the job", () => worker.GetJobState(jobId) is not ("Enqueued" or "Processing"));

        // Assert
        Assert.Equal(FailedState.StateName, worker.GetJobState(jobId));
        Assert.Contains("limit", worker.GetFailureReason(jobId), StringComparison.OrdinalIgnoreCase);
        NotificationLog log = Assert.Single(await GetLogsAsync(newsId));
        Assert.Equal((NotificationStatus.Failed, slotUtc), (log.Status, log.ScheduledSlotUtc));
        Assert.Empty(await GetMailsAsync(email, NEWSLETTER_SUBJECT));
        Assert.Equal(0, _newsApi.RequestCount);
    }

    /// <summary>
    /// Tests that a newsletter is not repeated if the mail server finally rejects it (M1), e.g. because the mailbox no
    /// longer exists. Previously, Hangfire repeated the whole job three times, and each time it used another request to the
    /// news API.
    /// </summary>
    [Fact]
    public async Task Worker_Should_FailJobWithoutRetry_When_MailServerRejectsNewsletter()
    {
        // Arrange
        await using FakeSmtpServer server = new(step => step == "RCPT" ? "550 5.1.1 Unknown mailbox" : null);
        (UserId userId, _, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, _) = await CreateDueSubscriptionAsync(userId.Value, token);
        await using WorkerTestHost worker = CreateWorker(settings: server.Settings);
        await worker.RunSchedulerAsync();
        string jobId = Assert.Single(worker.GetQueuedJobs(nameof(NotificationJobService.SendNewsDigestAsync), userId));
        worker.DeleteJob(Assert.Single(worker.GetQueuedJobs(nameof(NotificationJobService.SendVerificationMailAsync), userId)));

        // Act
        await worker.StartAsync();
        await WaitUntilAsync(worker, "the job", () => worker.GetJobState(jobId) is not ("Enqueued" or "Processing"));

        // Assert
        Assert.Equal(FailedState.StateName, worker.GetJobState(jobId));
        Assert.Contains("Unknown mailbox", worker.GetFailureReason(jobId));
        Assert.Equal(NotificationStatus.Failed, Assert.Single(await GetLogsAsync(newsId)).Status);
        Assert.Equal((1, 1), (_newsApi.RequestCount, server.ConnectionCount));
    }

    /// <summary>
    /// Tests that no mail is sent twice if the worker stops while the server accepts it (M25), e.g. during an update.
    /// Previously, the worker canceled the connection or saving the result, and sent the mail again after the restart.
    /// Another verification mail also made the code in the first one invalid.
    /// </summary>
    [Theory]
    [InlineData("END")]
    [InlineData("QUIT")]
    public async Task Mails_Should_BeSentOnce_When_WorkerStopsWhileSending(string step)
    {
        // Arrange: the server holds back its response until both mails have arrived
        TaskCompletionSource response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using FakeSmtpServer server = new();
        Task areSending = server.HoldBackResponses(step, count: 2, response.Task);
        (UserId userId, _, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, DateTime slotUtc) = await CreateDueSubscriptionAsync(userId.Value, token);
        (int unverifiedUserId, _) = await AuthIntegrationFlows.RegisterUserAsync(_client);

        // Act 1: stop the worker and let the server respond once the worker has canceled its jobs
        List<string> jobIds;
        await using (WorkerTestHost stoppedWorker = CreateWorker(settings: server.Settings))
        {
            await stoppedWorker.RunSchedulerAsync();
            jobIds =
            [
                .. stoppedWorker.GetQueuedJobs(nameof(NotificationJobService.SendNewsDigestAsync), userId),
                .. stoppedWorker.GetQueuedJobs(nameof(NotificationJobService.SendVerificationMailAsync), new UserId(unverifiedUserId)),
            ];
            Assert.Equal(2, jobIds.Count);
            await stoppedWorker.StartAsync();
            await areSending.WaitAsync(TimeSpan.FromSeconds(60));
            Task stopping = stoppedWorker.StopAsync();
            await Task.Delay(TimeSpan.FromSeconds(1));
            response.SetResult();
            await stopping;
        }

        // Act 2: start the worker again
        await using WorkerTestHost restartedWorker = CreateWorker(settings: server.Settings);
        await restartedWorker.StartAsync();
        await WaitUntilAsync(restartedWorker, "both jobs", () => CountSucceeded(restartedWorker, jobIds) == 2);

        // Assert
        KeyValuePair<string, int>[] mailsPerSubject =
            [.. server.Mails.CountBy(mail => FakeSmtpServer.GetHeader(mail.Content, "Subject"))];
        Assert.Equal(2, mailsPerSubject.Length);
        Assert.All(mailsPerSubject, mail => Assert.Equal(1, mail.Value));
        NotificationLog log = Assert.Single(await GetLogsAsync(newsId));
        Assert.Equal((NotificationStatus.Sent, slotUtc, 0), (log.Status, log.ScheduledSlotUtc, log.RetryCount));
    }

    /// <summary>
    /// Tests that a newsletter is sent after a restart if the worker stops before it can send it, e.g. while it waits for
    /// the news API. Stopping must only count as one failed attempt, or the newsletter could be lost.
    /// </summary>
    [Fact]
    public async Task Newsletter_Should_BeSentAfterRestart_When_WorkerStopsBeforeSending()
    {
        // Arrange
        (UserId userId, string email, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, DateTime slotUtc) = await CreateDueSubscriptionAsync(userId.Value, token);
        _newsApi.Release = new TaskCompletionSource().Task;

        // Act 1: stop the worker while it waits for the news API
        await using (WorkerTestHost stoppedWorker = CreateWorker())
        {
            await stoppedWorker.RunSchedulerAsync();
            await stoppedWorker.StartAsync();
            await WaitUntilAsync(stoppedWorker, "the request to the news API", () => _newsApi.RequestCount > 0);
            await stoppedWorker.StopAsync();
        }

        NotificationLog canceled = Assert.Single(await GetLogsAsync(newsId));
        Assert.Equal((NotificationStatus.Failed, 1), (canceled.Status, canceled.RetryCount));

        // Act 2: start it again
        _newsApi.Release = Task.CompletedTask;
        await using WorkerTestHost restartedWorker = CreateWorker();
        await restartedWorker.StartAsync();

        // Assert
        await WaitForMailAsync(restartedWorker, email, NEWSLETTER_SUBJECT);
        await AssertDeliveredOnceAsync(restartedWorker, email, newsId, slotUtc);
    }

    /// <summary>
    /// Tests that the jobs of both mails start again after five minutes if the worker crashes while it sends them (L43).
    /// This used to take 30 minutes. They must not start much earlier, because the newsletter is reserved for four minutes
    /// and would be skipped. Nothing else would send it, because the scheduler's next job only plans the next slot.
    /// </summary>
    [Fact]
    public async Task Mails_Should_BeSentAfterFiveMinutes_When_WorkerCrashesWhileSending()
    {
        // Arrange: the server only responds after the crash and does not accept the mails
        TaskCompletionSource response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using FakeSmtpServer server = new(step => step == "END" ? "554 Rejected" : null);
        Task areSending = server.HoldBackResponses("END", count: 2, response.Task);
        (UserId userId, string email, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, DateTime slotUtc) = await CreateDueSubscriptionAsync(userId.Value, token);
        (int unverifiedUserId, string unverifiedEmail) = await AuthIntegrationFlows.RegisterUserAsync(_client);

        // Act 1: from now on, use a copy of the database, as if the worker had crashed while sending both mails
        List<string> jobIds;
        await using (WorkerTestHost crashedWorker = CreateWorker(settings: server.Settings))
        {
            await crashedWorker.RunSchedulerAsync();
            jobIds =
            [
                .. crashedWorker.GetQueuedJobs(nameof(NotificationJobService.SendNewsDigestAsync), userId),
                .. crashedWorker.GetQueuedJobs(nameof(NotificationJobService.SendVerificationMailAsync), new UserId(unverifiedUserId)),
            ];
            Assert.Equal(2, jobIds.Count);
            await crashedWorker.StartAsync();
            await areSending.WaitAsync(TimeSpan.FromSeconds(60));
            _connectionString = await WorkerContainersFixture.CopyDatabaseAsync(_connectionString);
            response.SetResult();
        }

        // Act 2: start another worker, whose scheduler queues the newsletter again if the slot is still due
        await using WorkerTestHost worker = CreateWorker();
        await worker.RunSchedulerAsync();
        await worker.StartAsync();
        await WaitUntilAsync(worker, "the next slot", async () => await GetNextSlotAsync(newsId) > DateTime.UtcNow);

        // Act 3: wait until the worker has checked for jobs twice, half a minute before they may start again
        await SetStartOfJobsAsync(jobIds, TimeSpan.FromMinutes(4.5));
        await Task.Delay(TimeSpan.FromSeconds(5));
        Assert.Equal([ProcessingState.StateName, ProcessingState.StateName], jobIds.Select(worker.GetJobState));
        Assert.Empty(await GetMailsAsync(email, NEWSLETTER_SUBJECT));
        Assert.Empty(await GetMailsAsync(unverifiedEmail, VERIFICATION_SUBJECT));

        // Act 4: five minutes have passed
        await SetStartOfJobsAsync(jobIds, TimeSpan.FromMinutes(5));
        Stopwatch waitTime = Stopwatch.StartNew();
        await WaitUntilAsync(worker, "both jobs", () => CountSucceeded(worker, jobIds) == 2);

        // Assert
        Assert.InRange(waitTime.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(30));
        Assert.Single(await GetMailsAsync(unverifiedEmail, VERIFICATION_SUBJECT));
        await AssertDeliveredOnceAsync(worker, email, newsId, slotUtc);
    }

    /// <summary>
    /// Tests that the worker also starts and delivers newsletters if Redis is not available (M3). It only needs Redis to
    /// share its rate limits with other workers. Previously, it crashed on startup.
    /// </summary>
    [Fact]
    public async Task Worker_Should_DeliverNewsletter_When_RedisIsNotAvailable()
    {
        // Arrange
        (UserId userId, string email, string token) = await RegisterVerifiedUserAsync();
        (NewsletterId newsId, DateTime slotUtc) = await CreateDueSubscriptionAsync(userId.Value, token);
        await using WorkerTestHost worker = CreateWorker(settings: ("ConnectionStrings:Redis", "127.0.0.1:1"));

        // Act
        await worker.StartAsync();
        worker.TriggerRecurringJob(RecurringJobHostExtensions.NEWSLETTER_SCHEDULER_ID);

        // Assert
        await WaitForMailAsync(worker, email, NEWSLETTER_SUBJECT);
        await AssertDeliveredOnceAsync(worker, email, newsId, slotUtc);
    }

    /// <summary>
    /// Tests that changing subscriptions does not start the scheduler (H6). It runs every minute anyway and checks the
    /// subscriptions of all users, so every user could have started as many additional runs as they wanted. If queuing one
    /// failed, the API also returned an error after it had saved the change (L17).
    /// </summary>
    [Fact]
    public async Task Api_Should_NotStartScheduler_When_SubscriptionChanges()
    {
        // Arrange: the API could start the scheduler, but no worker processes the jobs
        (UserId userId, _, string token) = await RegisterVerifiedUserAsync();
        await using WorkerTestHost worker = CreateWorker();
        worker.AddRecurringJobs();
        long jobsBefore = worker.GetQueuedJobCount();

        // Act
        string path = $"/api/v1/users/{userId.Value}/newsletter-subscriptions";
        Dictionary<string, object> subscription = new()
        {
            ["keywords"] = new[] { "worker" },
            ["sendOnWeekdays"] = new[] { "Monday" },
            ["sendAtTimes"] = new[] { "09:00:00" },
        };
        using HttpResponseMessage created = await SendAsync(HttpMethod.Post, path, token, subscription);
        int id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("subscriptionId").GetInt32();
        subscription["id"] = id;
        subscription["userId"] = userId.Value;
        subscription["isEnabled"] = true;
        using HttpResponseMessage updated = await SendAsync(HttpMethod.Put, $"{path}/{id}", token, subscription);
        using HttpResponseMessage deleted = await SendAsync(HttpMethod.Delete, $"{path}/{id}", token, body: null);

        // Assert
        Assert.True(updated.IsSuccessStatusCode && deleted.IsSuccessStatusCode, $"{updated.StatusCode} {deleted.StatusCode}");
        Assert.Equal(jobsBefore, worker.GetQueuedJobCount());
    }

    /// <summary>
    /// Tests that Hangfire finds jobs exactly when they are due (M26), also with tables of an older version. They stored the
    /// times as FLOAT, which would round the first one down and the second one up, by about half a minute each.
    /// </summary>
    [Theory]
    [InlineData(1_796_008_740)]
    [InlineData(1_796_008_800)]
    public async Task Jobs_Should_BeFound_When_TheyAreDue(long dueAt)
    {
        // Arrange
        _ = new MySqlStorage(_connectionString, new MySqlStorageOptions { TablesPrefix = "Hangfire" });
        await using (HermesDbContext db = CreateDbContext())
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE HangfireSet MODIFY Score FLOAT NOT NULL");
        await using WorkerTestHost worker = CreateWorker();
        using IStorageConnection storage = worker.OpenStorage();

        // Act
        using (IWriteOnlyTransaction transaction = storage.CreateWriteTransaction())
        {
            transaction.AddToSet("test", "job", dueAt);
            transaction.Commit();
        }

        // Assert
        Assert.Null(storage.GetFirstByLowestScoreFromSet("test", 0, dueAt - 1));
        Assert.Equal("job", storage.GetFirstByLowestScoreFromSet("test", 0, dueAt));
    }

    /// <summary>
    /// Tests that the worker does not start with a signing key that has been published (M18). Anyone could use it to cancel
    /// the newsletters of other users.
    /// </summary>
    [Fact]
    public async Task Worker_Should_NotStart_When_SigningKeyIsPublished()
    {
        await using WorkerTestHost worker = WorkerTestHost.Create(
            _connectionString, containers, _newsApi, settings: ("Unsubscribe:SigningKey", "DEV_LOCAL_SIGNING_KEY_MIN_32_CHARS_LONG_SECRET"));

        OptionsValidationException exception = await Assert.ThrowsAsync<OptionsValidationException>(worker.StartAsync);

        Assert.Contains("Unsubscribe:SigningKey has been published", exception.Message);
    }

    private WorkerTestHost CreateWorker(bool demoMode = false, params (string Name, string? Value)[] settings) =>
        WorkerTestHost.Create(_connectionString, containers, _newsApi, demoMode, settings);

    private HermesDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<HermesDbContext>()
            .UseMySql(_connectionString, HermesMySqlServerVersionConstants.PinnedMysql84)
            .Options);

    private async Task<(UserId UserId, string Email, string Token)> RegisterVerifiedUserAsync()
    {
        (int id, string email) = await AuthIntegrationFlows.RegisterUserAsync(_client);
        UserId userId = new(id);
        await using HermesDbContext db = CreateDbContext();
        await db.Users.Where(user => user.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsEmailVerified, true));
        return (userId, email, await AuthIntegrationFlows.LoginAndGetAccessAsync(_client, email, AuthIntegrationFlows.DEFAULT_PASSWORD));
    }

    /// <summary>
    /// Subscribes through the API. The regular slot is three days away, so this moves it to two minutes ago, as if the
    /// worker had not been running at that time.
    /// </summary>
    private async Task<(NewsletterId NewsId, DateTime SlotUtc)> CreateDueSubscriptionAsync(int userId, string token)
    {
        using HttpResponseMessage response = await PostAsync($"/api/v1/users/{userId}/newsletter-subscriptions", token, new
        {
            keywords = new[] { "worker" },
            sendOnWeekdays = new[] { DateTime.UtcNow.AddDays(3).DayOfWeek.ToString() },
            sendAtTimes = new[] { "09:00:00" },
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        NewsletterId newsId = new((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("subscriptionId").GetInt32());

        DateTime now = DateTime.UtcNow;
        DateTime slotUtc = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc).AddMinutes(-2);
        await using HermesDbContext db = CreateDbContext();
        await db.NewsletterSubscriptions.Where(news => news.Id == newsId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(news => news.NextDigestSlotUtc, slotUtc));
        return (newsId, slotUtc);
    }

    /// <summary>
    /// Changes all stored times as if the jobs of interrupted mails had started this long ago. MySQL's clock decides when
    /// jobs start again, and the worker's clock decides everything else.
    /// </summary>
    private async Task SetStartOfJobsAsync(List<string> jobIds, TimeSpan age)
    {
        DateTime startedAtUtc = DateTime.UtcNow - age;
        await using HermesDbContext db = CreateDbContext();
        foreach (string jobId in jobIds)
        {
            Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                $"UPDATE HangfireJobQueue SET FetchedAt = UTC_TIMESTAMP() - INTERVAL {(int)age.TotalSeconds} SECOND WHERE JobId = {jobId}"));
        }

        await db.NotificationLogs.ExecuteUpdateAsync(setters => setters.SetProperty(log => log.CreatedAtUtc, startedAtUtc));
        await db.VerificationMails.ExecuteUpdateAsync(setters => setters.SetProperty(mail => mail.SentAtUtc, startedAtUtc));
    }

    private async Task<DateTime?> GetNextSlotAsync(NewsletterId newsId)
    {
        await using HermesDbContext db = CreateDbContext();
        return await db.NewsletterSubscriptions.Where(news => news.Id == newsId)
            .Select(news => news.NextDigestSlotUtc).SingleAsync();
    }

    private Task<HttpResponseMessage> PostAsync(string path, string token, object body) =>
        SendAsync(HttpMethod.Post, path, token, body);

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string token, object? body)
    {
        using HttpRequestMessage request = new(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    private async Task<List<MimeMessage>> GetMailsAsync(string email, string subject) =>
        [.. (await containers.MailHog.GetMailsAsync(email)).Where(mail => mail.Subject?.StartsWith(subject, StringComparison.Ordinal) == true)];

    private async Task<List<NotificationLog>> GetLogsAsync(NewsletterId newsId)
    {
        await using HermesDbContext db = CreateDbContext();
        return await db.NotificationLogs.AsNoTracking().Where(log => log.NewsId == newsId).ToListAsync();
    }

    /// <summary>
    /// Checks that exactly one newsletter arrived, the slot is completed, and the next slot is in the future. The worker
    /// saves this shortly after sending the mail, so the check waits for it.
    /// </summary>
    private async Task AssertDeliveredOnceAsync(WorkerTestHost worker, string email, NewsletterId newsId, DateTime slotUtc)
    {
        await WaitUntilAsync(worker, "the completed slot", async () =>
            await GetNextSlotAsync(newsId) > DateTime.UtcNow
            && (await GetLogsAsync(newsId)).Any(log => log.Status == NotificationStatus.Sent));

        NotificationLog delivered = Assert.Single(await GetLogsAsync(newsId));
        Assert.Equal((NotificationStatus.Sent, slotUtc), (delivered.Status, delivered.ScheduledSlotUtc));
        Assert.Single(await GetMailsAsync(email, NEWSLETTER_SUBJECT));
    }

    private static int CountSucceeded(WorkerTestHost worker, List<string> jobIds) =>
        jobIds.Count(jobId => worker.GetJobState(jobId) == SucceededState.StateName);

    private async Task<MimeMessage> WaitForMailAsync(WorkerTestHost worker, string email, string subject)
    {
        await WaitUntilAsync(worker, $"the mail \"{subject}\" to {email}", async () => (await GetMailsAsync(email, subject)).Count > 0);
        return (await GetMailsAsync(email, subject))[0];
    }

    private static Task WaitUntilAsync(WorkerTestHost worker, string description, Func<bool> condition) =>
        WaitUntilAsync(worker, description, () => Task.FromResult(condition()));

    private static async Task WaitUntilAsync(WorkerTestHost worker, string description, Func<Task<bool>> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(90));
        while (!await condition())
        {
            if (timeout.IsCancellationRequested)
                Assert.Fail($"Timeout while waiting for {description}. {worker.DescribeErrors()}");

            await Task.Delay(250);
        }
    }
}
