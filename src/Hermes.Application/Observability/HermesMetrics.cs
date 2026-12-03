using System.Diagnostics.Metrics;

namespace Hermes.Application.Observability;

/// <summary>
/// Measures what Hermes does, for dashboards and alerts (meter <see cref="METER_NAME"/>). OpenTelemetry exports the values
/// when it is turned on. Without a listener, recording costs almost nothing.
/// </summary>
/// <remarks>
/// The counters report every known result from the start, with 0. Prometheus does not count the first value of a series
/// as an increase, so otherwise an alert would miss the first failure, or all newsletters that were missed at once.
/// </remarks>
public sealed class HermesMetrics : IDisposable
{
    /// <summary>The name of the meter, which OpenTelemetry must know.</summary>
    public const string METER_NAME = "Hermes";

    /// <summary>The newsletter or mail was sent.</summary>
    public const string SENT = "sent";

    /// <summary>There was nothing to send, e.g. no matching articles.</summary>
    public const string SKIPPED = "skipped";

    /// <summary>The attempt failed. The worker may try again.</summary>
    public const string FAILED = "failed";

    /// <summary>The limit of mails was reached, so none was sent.</summary>
    public const string LIMITED = "limited";

    /// <summary>A mail with a code to verify the address.</summary>
    public const string VERIFICATION_MAIL = "verification";

    /// <summary>A mail with a link for a new password.</summary>
    public const string PASSWORD_RESET_MAIL = "password_reset";

    /// <summary>
    /// The limits of the buckets for the duration of a newsletter, in seconds. The default limits of OpenTelemetry are
    /// meant for milliseconds. A newsletter is canceled after 90 seconds.
    /// </summary>
    public static readonly IReadOnlyList<double> NewsletterDurationBuckets = [0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 90];

    private static readonly string[] NewsletterResults = [SENT, SKIPPED, FAILED];
    private static readonly string[] MailKinds = [VERIFICATION_MAIL, PASSWORD_RESET_MAIL];
    private static readonly string[] MailResults = [SENT, LIMITED, FAILED];

    private readonly long[] _newsletters = new long[NewsletterResults.Length];
    private readonly long[] _mails = new long[MailKinds.Length * MailResults.Length];
    private readonly Histogram<double> _newsletterDuration;
    private long _schedulerRuns;
    private long _queuedNewsletters;
    private long _missedNewsletters;

    /// <summary>
    /// Creates the meter and its instruments. The application uses one instance; tests can use their own.
    /// </summary>
    public HermesMetrics()
    {
        Meter = new Meter(METER_NAME);
        Meter.CreateObservableCounter(
            "hermes.newsletters",
            () => NewsletterResults.Select((result, index) => new Measurement<long>(Read(_newsletters, index), Tag("result", result))),
            "{newsletter}",
            "Newsletters that the worker handled, by result: sent, skipped, or failed.");
        _newsletterDuration = Meter.CreateHistogram(
            "hermes.newsletter.duration",
            "s",
            "How long fetching the articles and sending one newsletter took.",
            tags: null,
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = NewsletterDurationBuckets });
        Meter.CreateObservableCounter(
            "hermes.mails",
            () => MailKinds.SelectMany((kind, kindIndex) => MailResults.Select((result, resultIndex) => new Measurement<long>(
                Read(_mails, (kindIndex * MailResults.Length) + resultIndex), Tag("kind", kind), Tag("result", result)))),
            "{mail}",
            "Mails with codes and links, by kind (verification, password_reset) and result (sent, limited, failed).");
        Meter.CreateObservableCounter(
            "hermes.scheduler.runs",
            () => Volatile.Read(ref _schedulerRuns),
            "{run}",
            "Runs of the scheduler, which looks for due newsletters every minute.");
        Meter.CreateObservableCounter(
            "hermes.scheduler.queued",
            () => Volatile.Read(ref _queuedNewsletters),
            "{newsletter}",
            "Newsletters that the scheduler queued because they were due.");
        Meter.CreateObservableCounter(
            "hermes.scheduler.missed",
            () => Volatile.Read(ref _missedNewsletters),
            "{newsletter}",
            "Newsletters that were due too long ago, e.g. because the worker was stopped. They are planned again without sending.");
    }

    /// <summary>The meter with all instruments.</summary>
    public Meter Meter { get; }

    /// <summary>The instance of the application, for classes that tests create without one.</summary>
    public static HermesMetrics Shared { get; } = new();

    /// <summary>
    /// Records the result of one newsletter and how long it took.
    /// </summary>
    /// <param name="result"><see cref="SENT"/>, <see cref="SKIPPED"/>, or <see cref="FAILED"/>.</param>
    /// <param name="duration">The time from the start of the attempt until its result.</param>
    public void RecordNewsletter(string result, TimeSpan duration)
    {
        Interlocked.Increment(ref _newsletters[IndexOf(NewsletterResults, result, nameof(result))]);
        _newsletterDuration.Record(duration.TotalSeconds, Tag("result", result));
    }

    /// <summary>
    /// Records a mail with a code or a link.
    /// </summary>
    /// <param name="kind"><see cref="VERIFICATION_MAIL"/> or <see cref="PASSWORD_RESET_MAIL"/>.</param>
    /// <param name="result"><see cref="SENT"/>, <see cref="LIMITED"/>, or <see cref="FAILED"/>.</param>
    public void RecordMail(string kind, string result) =>
        Interlocked.Increment(ref _mails[(IndexOf(MailKinds, kind, nameof(kind)) * MailResults.Length) + IndexOf(MailResults, result, nameof(result))]);

    /// <summary>
    /// Records one run of the scheduler. A run without due newsletters counts as well, so an alert can tell that the
    /// scheduler stopped.
    /// </summary>
    /// <param name="queued">The newsletters that were queued.</param>
    /// <param name="missed">The newsletters that were due too long ago and planned again without sending.</param>
    public void RecordSchedulerRun(int queued, int missed)
    {
        Interlocked.Increment(ref _schedulerRuns);
        Interlocked.Add(ref _queuedNewsletters, queued);
        Interlocked.Add(ref _missedNewsletters, missed);
    }

    /// <inheritdoc />
    public void Dispose() => Meter.Dispose();

    private static long Read(long[] counts, int index) => Volatile.Read(ref counts[index]);

    private static KeyValuePair<string, object?> Tag(string name, string value) => new(name, value);

    /// <summary>
    /// Finds a known tag value. An unknown one is a mistake in the code, and it would create a series that no dashboard
    /// shows.
    /// </summary>
    private static int IndexOf(string[] values, string value, string parameterName)
    {
        int index = Array.IndexOf(values, value);
        return index >= 0 ? index : throw new ArgumentOutOfRangeException(parameterName, value, $"Expected one of: {string.Join(", ", values)}.");
    }
}
