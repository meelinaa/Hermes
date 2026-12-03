using Hangfire.Common;
using Hangfire.Storage;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Domain.ValueObjects;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Messaging.Hangfire;

/// <summary>
/// Tests that the worker can still run jobs that were queued before an update. Hangfire stores their class, method, and
/// parameters, so these must not change. If this is necessary, keep the old method until no such jobs are left. The texts
/// are from a real database.
/// </summary>
public sealed class QueuedJobTests
{
    [Fact]
    public void QueuedVerificationMail_Should_StillWork()
    {
        // Act
        Job job = Load(
            """
            {"Type":"Hermes.Application.Services.NotificationLogs.NotificationJobService, Hermes.Application","Method":"SendVerificationMailAsync","ParameterTypes":"[\"Hermes.Domain.ValueObjects.UserId, Hermes.Domain\",\"System.Threading.CancellationToken, mscorlib\"]","Arguments":"[\"{\\\"Value\\\":1}\",null]"}
            """);

        // Assert
        Assert.Equal((typeof(NotificationJobService), "SendVerificationMailAsync"), (job.Type, job.Method.Name));
        Assert.Equal(new UserId(1), job.Args[0]);
    }

    /// <summary>
    /// Without an account, the API queues the job with the id 0 (see <see cref="NotificationJobService.SendPasswordResetMailAsync"/>).
    /// Hangfire leaves out default values, so it is stored as {}.
    /// </summary>
    [Fact]
    public void QueuedPasswordResetMail_Should_StillWork()
    {
        // Act
        Job job = Load(
            """
            {"Type":"Hermes.Application.Services.NotificationLogs.NotificationJobService, Hermes.Application","Method":"SendPasswordResetMailAsync","ParameterTypes":"[\"Hermes.Domain.ValueObjects.UserId, Hermes.Domain\",\"System.Threading.CancellationToken, mscorlib\"]","Arguments":"[\"{}\",null]"}
            """);

        // Assert
        Assert.Equal((typeof(NotificationJobService), "SendPasswordResetMailAsync"), (job.Type, job.Method.Name));
        Assert.Equal(new UserId(0), job.Args[0]);
    }

    [Fact]
    public void QueuedNewsletter_Should_StillWork()
    {
        // Act
        Job job = Load(
            """
            {"Type":"Hermes.Application.Services.NotificationLogs.NotificationJobService, Hermes.Application","Method":"SendNewsDigestAsync","ParameterTypes":"[\"Hermes.Domain.ValueObjects.UserId, Hermes.Domain\",\"Hermes.Domain.ValueObjects.NewsletterId, Hermes.Domain\",\"System.DateTime, mscorlib\",\"System.Threading.CancellationToken, mscorlib\"]","Arguments":"[\"{\\\"Value\\\":3}\",\"{\\\"Value\\\":1}\",\"2026-11-30T09:00:00.0000000Z\",null]"}
            """);

        // Assert: the slot must stay in UTC
        Assert.Equal((typeof(NotificationJobService), "SendNewsDigestAsync"), (job.Type, job.Method.Name));
        Assert.Equal(
            [new UserId(3), new NewsletterId(1), new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc)],
            job.Args.Take(3));
        Assert.Equal(DateTimeKind.Utc, ((DateTime)job.Args[2]).Kind);
    }

    private static Job Load(string invocationData) => InvocationData.DeserializePayload(invocationData).DeserializeJob();
}
