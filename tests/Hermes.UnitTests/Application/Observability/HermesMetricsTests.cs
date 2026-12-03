using System.Diagnostics.Metrics;
using Hermes.Application.Observability;
using Hermes.Application.Services.Newsletter;
using Hermes.UnitTests.TestHelpers;
using Xunit;

namespace Hermes.UnitTests.Application.Observability;

/// <summary>
/// The metrics of Hermes for dashboards and alerts (<see cref="HermesMetrics"/>).
/// </summary>
public sealed class HermesMetricsTests : IDisposable
{
    private readonly MetricRecorder _recorder = new();

    /// <summary>
    /// Every known result is reported from the start, with 0. Otherwise, the series of a failure would only start with
    /// the first failure, and the dashboard would show no data instead of 0.
    /// </summary>
    [Fact]
    public void Counters_Should_ReportEachResultFromTheStart()
    {
        Assert.Equal(["0 result=sent", "0 result=skipped", "0 result=failed"], _recorder.Get("hermes.newsletters", withZeros: true));
        Assert.Equal(
            [
                "0 kind=verification,result=sent",
                "0 kind=verification,result=limited",
                "0 kind=verification,result=failed",
                "0 kind=password_reset,result=sent",
                "0 kind=password_reset,result=limited",
                "0 kind=password_reset,result=failed",
            ],
            _recorder.Get("hermes.mails", withZeros: true));
        Assert.All(["hermes.scheduler.runs", "hermes.scheduler.queued", "hermes.scheduler.missed"], name => Assert.Equal(["0"], _recorder.Get(name, withZeros: true)));
    }

    /// <summary>
    /// The counters add up, like OpenTelemetry exports them. Each kind of mail has its own count.
    /// </summary>
    [Fact]
    public void Counters_Should_AddUp()
    {
        // Act
        _recorder.Metrics.RecordNewsletter(HermesMetrics.SENT, TimeSpan.FromSeconds(2));
        _recorder.Metrics.RecordNewsletter(HermesMetrics.SENT, TimeSpan.FromSeconds(0.5));
        _recorder.Metrics.RecordNewsletter(HermesMetrics.FAILED, TimeSpan.FromSeconds(90));
        _recorder.Metrics.RecordMail(HermesMetrics.PASSWORD_RESET_MAIL, HermesMetrics.LIMITED);
        _recorder.Metrics.RecordMail(HermesMetrics.VERIFICATION_MAIL, HermesMetrics.FAILED);
        _recorder.Metrics.RecordSchedulerRun(queued: 3, missed: 2);
        _recorder.Metrics.RecordSchedulerRun(queued: 0, missed: 0);

        // Assert
        Assert.Equal(["2 result=sent", "1 result=failed"], _recorder.Get("hermes.newsletters"));
        Assert.Equal(["2 result=sent", "0.5 result=sent", "90 result=failed"], _recorder.Get("hermes.newsletter.duration"));
        Assert.Equal(["1 kind=verification,result=failed", "1 kind=password_reset,result=limited"], _recorder.Get("hermes.mails"));
        Assert.Equal(["2"], _recorder.Get("hermes.scheduler.runs"));
        Assert.Equal(["3"], _recorder.Get("hermes.scheduler.queued"));
        Assert.Equal(["2"], _recorder.Get("hermes.scheduler.missed"));
    }

    /// <summary>
    /// An unknown result or kind is a mistake in the code. It would create a series that no dashboard or alert shows.
    /// </summary>
    [Fact]
    public void Unknown_values_Should_BeRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _recorder.Metrics.RecordNewsletter("Sent", TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => _recorder.Metrics.RecordNewsletter(HermesMetrics.LIMITED, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => _recorder.Metrics.RecordMail("newsletter", HermesMetrics.SENT));
        Assert.Throws<ArgumentOutOfRangeException>(() => _recorder.Metrics.RecordMail(HermesMetrics.VERIFICATION_MAIL, HermesMetrics.SKIPPED));
    }

    /// <summary>
    /// The duration is measured in seconds. The default buckets of OpenTelemetry are meant for milliseconds: almost every
    /// newsletter would fall into the first one, so the dashboard could not tell 0.2 from 4 seconds.
    /// </summary>
    [Fact]
    public void Duration_Should_UseBucketsForSeconds()
    {
        Instrument duration = Assert.Single(GetInstruments(), instrument => instrument.Name == "hermes.newsletter.duration");
        Assert.Equal("s", duration.Unit);
        Assert.Equal(HermesMetrics.NewsletterDurationBuckets, ((Histogram<double>)duration).Advice?.HistogramBucketBoundaries);
        Assert.Equal(NewsletterDigestLoggingDecorator.MaxPreparationTime.TotalSeconds, HermesMetrics.NewsletterDurationBuckets[^1]);
    }

    public void Dispose() => _recorder.Dispose();

    private List<Instrument> GetInstruments()
    {
        List<Instrument> instruments = [];
        using MeterListener listener = new()
        {
            InstrumentPublished = (instrument, _) =>
            {
                if (instrument.Meter == _recorder.Metrics.Meter)
                    instruments.Add(instrument);
            },
        };
        listener.Start();
        return instruments;
    }
}
