using Hangfire.States;
using Hermes.Application.Services.NotificationLogs;

namespace Hermes.Worker.Filters.Hangfire;

/// <summary>
/// Puts newsletters into their own queue, also when they are tried again. This queue has its own threads, so many or slow
/// newsletters do not hold up verification mails and recurring jobs.
/// </summary>
public sealed class NewsletterQueueFilter : IElectStateFilter
{
    public const string QUEUE_NAME = "newsletters";

    /// <summary>
    /// Changes the queue whenever a newsletter is about to be queued.
    /// </summary>
    /// <param name="context">The job and its next state.</param>
    public void OnStateElection(ElectStateContext context)
    {
        if (context.CandidateState is EnqueuedState enqueued
            && context.BackgroundJob.Job?.Method.Name == nameof(NotificationJobService.SendNewsDigestAsync))
        {
            enqueued.Queue = QUEUE_NAME;
        }
    }
}
