using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Globalization;
using Hermes.Application.Observability;

namespace Hermes.UnitTests.TestHelpers;

/// <summary>
/// Records the measurements of its own <see cref="HermesMetrics"/>. Tests that run at the same time use other instances,
/// so their measurements are not recorded here.
/// </summary>
public sealed class MetricRecorder : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentQueue<(string Instrument, double Value, string Measurement)> _recorded = new();
    private readonly ConcurrentQueue<(string Instrument, double Value, string Measurement)> _observed = new();

    /// <summary>
    /// Creates the metrics and starts recording.
    /// </summary>
    public MetricRecorder()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter == Metrics.Meter)
                listener.EnableMeasurementEvents(instrument);
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Add(instrument, value, tags));
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Add(instrument, value, tags));
        _listener.Start();
    }

    /// <summary>The metrics to pass to the class under test.</summary>
    public HermesMetrics Metrics { get; } = new();

    /// <summary>
    /// Returns the measurements of one instrument, e.g. "1 kind=verification,result=sent". For a counter, these are the
    /// current totals, like OpenTelemetry exports them. For a histogram, these are the single values in their order.
    /// </summary>
    /// <param name="instrument">The name of the instrument, e.g. "hermes.mails".</param>
    /// <param name="withZeros">Whether totals of 0 are included as well.</param>
    /// <returns>The value and the tags, sorted by name.</returns>
    public IReadOnlyList<string> Get(string instrument, bool withZeros = false)
    {
        _observed.Clear();
        _listener.RecordObservableInstruments();
        return
        [
            .. _observed.Concat(_recorded)
                .Where(measurement => measurement.Instrument == instrument && (withZeros || measurement.Value != 0))
                .Select(measurement => measurement.Measurement)
        ];
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _listener.Dispose();
        Metrics.Dispose();
    }

    private void Add(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        string tagText = string.Join(",", tags.ToArray().OrderBy(tag => tag.Key, StringComparer.Ordinal).Select(tag => $"{tag.Key}={tag.Value}"));
        (instrument.IsObservable ? _observed : _recorded)
            .Enqueue((instrument.Name, value, $"{value.ToString(CultureInfo.InvariantCulture)} {tagText}".TrimEnd()));
    }
}
