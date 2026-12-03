using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hermes.Application.Options.Newsletter;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;
using Hermes.Worker.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Messaging.Hangfire;

/// <summary>
/// Hangfire stores the class, the method, and the types of the parameters of every job, and the worker finds the method again
/// by these names. A job that waits during an update would fail if one of them changed. This test lists all jobs that Hermes
/// creates, so such a change cannot happen unnoticed.
/// <para>
/// If you change a job on purpose: keep the old method until no such jobs are left, add the new one here, and add a stored
/// job to <see cref="QueuedJobTests"/>.
/// </para>
/// </summary>
public sealed class JobContractTests
{
    private const string NOTIFICATIONS = "Hermes.Application.Services.NotificationLogs.NotificationJobService, Hermes.Application";

    /// <summary>The jobs that the API queues.</summary>
    private static readonly string[] QueuedJobs =
    [
        $"{NOTIFICATIONS}: SendNewsDigestAsync(UserId, NewsletterId, DateTime, CancellationToken)",
        $"{NOTIFICATIONS}: SendPasswordResetMailAsync(UserId, CancellationToken)",
        $"{NOTIFICATIONS}: SendVerificationMailAsync(UserId, CancellationToken)",
    ];

    /// <summary>The jobs that the worker runs regularly, with their ID.</summary>
    private static readonly string[] RecurringJobs =
    [
        "newsletter-scheduler = Hermes.Application.Ports.Inbound.INewsletterSchedulerRunner, Hermes.Application: RunAsync(CancellationToken)",
        "old-data-cleanup = Hermes.Application.Ports.Inbound.IOldDataCleanup, Hermes.Application: RunAsync(CancellationToken)",
        "outbox-cleanup = Hermes.Application.Ports.Inbound.IOutboxMessageProcessor, Hermes.Application: DeleteFinishedMessagesAsync(CancellationToken)",
        "outbox-message-processor = Hermes.Application.Ports.Inbound.IOutboxMessageProcessor, Hermes.Application: ProcessPendingMessagesAsync(Int32, CancellationToken)",
        "stale-notification-reaper = Hermes.Application.Ports.Inbound.IStaleNotificationReaper, Hermes.Application: RunAsync(CancellationToken)",
        "verification-mail-cleanup = Hermes.Application.Ports.Inbound.IVerificationMailCleanup, Hermes.Application: RunAsync(CancellationToken)",
    ];

    [Fact]
    public void Queued_jobs_Should_KeepTheirNames()
    {
        // Arrange
        List<Job> jobs = [];
        Mock<IBackgroundJobClient> client = new();
        client.Setup(c => c.Create(It.IsAny<Job>(), It.IsAny<IState>()))
            .Callback((Job job, IState _) => jobs.Add(job))
            .Returns("job");

        // Act
        new NewsDigestJobWrapper(client.Object).EnqueueSendNewsDigest(new UserId(1), new NewsletterId(2), DateTime.UtcNow);
        new VerificationMailJobWrapper(client.Object).EnqueueSendVerificationMail(new UserId(1));
        new PasswordResetMailJobWrapper(client.Object).EnqueueSendPasswordResetMail(new UserId(1));

        // Assert
        Assert.Equal(QueuedJobs, jobs.Select(Describe).Order(StringComparer.Ordinal));
        Assert.All(jobs, AssertWorkerFindsMethod);
    }

    [Fact]
    public void Recurring_jobs_Should_KeepTheirNames()
    {
        // Arrange
        Dictionary<string, Job> jobs = [];
        Mock<IRecurringJobManager> manager = new();
        manager.Setup(m => m.AddOrUpdate(It.IsAny<string>(), It.IsAny<Job>(), It.IsAny<string>(), It.IsAny<RecurringJobOptions>()))
            .Callback((string id, Job job, string _, RecurringJobOptions _) => jobs[id] = job);
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(manager.Object);
        builder.Services.AddSingleton(Options.Create(new NewsletterOptions()));
        using IHost host = builder.Build();

        // Act
        host.AddHermesRecurringJobs();

        // Assert
        Assert.Equal(RecurringJobs, jobs.Select(job => $"{job.Key} = {Describe(job.Value)}").Order(StringComparer.Ordinal));
        Assert.All(jobs.Values, AssertWorkerFindsMethod);
    }

    /// <summary>
    /// The names as Hangfire stores them: the type with its assembly but without its version, the method, and its parameters.
    /// </summary>
    private static string Describe(Job job) =>
        $"{job.Type.FullName}, {job.Type.Assembly.GetName().Name}: {job.Method.Name}({string.Join(", ", job.Method.GetParameters().Select(p => p.ParameterType.Name))})";

    /// <summary>
    /// The worker finds the type by its name and the method by its name and the types of its parameters.
    /// </summary>
    private static void AssertWorkerFindsMethod(Job job)
    {
        Type? type = Type.GetType($"{job.Type.FullName}, {job.Type.Assembly.GetName().Name}");
        Assert.NotNull(type);
        Assert.NotNull(type.GetMethod(job.Method.Name, [.. job.Method.GetParameters().Select(p => p.ParameterType)]));
    }
}
