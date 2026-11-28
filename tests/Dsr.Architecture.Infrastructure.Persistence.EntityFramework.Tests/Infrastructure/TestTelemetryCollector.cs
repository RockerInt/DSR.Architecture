using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// In-memory OpenTelemetry collector for test assertions (Testing-Governance-Plan §5.5).
///
/// Captures both <b>spans</b> (via <see cref="ActivityListener"/>) and <b>metrics</b>
/// (via <see cref="MeterListener"/>). Scoped to the test method via <see cref="IDisposable"/>.
///
/// Thread-safe: uses <see cref="ConcurrentBag{T}"/> for all collected data.
///
/// <b>Spans:</b> Activities from a named <see cref="ActivitySource"/> are captured when
/// they stop. Use <see cref="FindByName"/> / <see cref="FindAllByName"/> to query.
///
/// <b>Metrics:</b> When a <c>meterName</c> is provided, all instruments published by that
/// <see cref="Meter"/> are subscribed. Measurements are captured as <see cref="MetricMeasurement"/>
/// records. Use <see cref="FindMeasurements"/> / <see cref="SumCounter"/> /
/// <see cref="GetHistogramValues"/> to query.
/// </summary>
internal sealed class TestTelemetryCollector : IDisposable
{
    private readonly ActivityListener _activityListener;
    private readonly ConcurrentBag<Activity> _activities = new();

    private readonly MeterListener? _meterListener;
    private readonly ConcurrentBag<MetricMeasurement> _measurements = new();

    /// <summary>
    /// Creates a collector scoped to a single test method.
    /// </summary>
    /// <param name="activitySourceName">
    /// The <see cref="ActivitySource.Name"/> to listen to for span capture.
    /// </param>
    /// <param name="meterName">
    /// Optional. When provided, subscribes to all instruments from the <see cref="Meter"/>
    /// with this name and captures their measurements.
    /// </param>
    public TestTelemetryCollector(string activitySourceName, string? meterName = null)
        : this(activitySourceName, meterName is null ? null : instrument => instrument.Meter.Name == meterName)
    {
    }

    /// <summary>
    /// Creates a collector that captures measurements from one <see cref="Meter"/>
    /// instance only, so tests running in parallel with other instances of the same
    /// meter name cannot leak measurements into it.
    /// </summary>
    public TestTelemetryCollector(string activitySourceName, Meter meter)
        : this(activitySourceName, instrument => ReferenceEquals(instrument.Meter, meter))
    {
    }

    private TestTelemetryCollector(string activitySourceName, Func<Instrument, bool>? includeInstrument)
    {
        // ── Span collection (existing) ──────────────────────────────────────
        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == activitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _activities.Add(activity)
        };
        ActivitySource.AddActivityListener(_activityListener);

        // ── Metric collection (Phase 5) ─────────────────────────────────────
        if (includeInstrument is not null)
        {
            _meterListener = new MeterListener();
            _meterListener.InstrumentPublished = (instrument, listener) =>
            {
                if (includeInstrument(instrument))
                    listener.EnableMeasurementEvents(instrument);
            };

            _meterListener.SetMeasurementEventCallback<long>(RecordMeasurement);
            _meterListener.SetMeasurementEventCallback<double>(RecordMeasurement);
            _meterListener.SetMeasurementEventCallback<int>(RecordMeasurement);
            _meterListener.Start();
        }
    }

    // ── Span query methods ──────────────────────────────────────────────────

    /// <summary>All activities captured since this collector was created.</summary>
    public IReadOnlyList<Activity> Activities => _activities.ToList();

    /// <summary>Finds the first activity matching the given operation name.</summary>
    public Activity? FindByName(string operationName) =>
        _activities.FirstOrDefault(a => a.OperationName == operationName);

    /// <summary>Finds all activities matching the given operation name.</summary>
    public IReadOnlyList<Activity> FindAllByName(string operationName) =>
        _activities.Where(a => a.OperationName == operationName).ToList();

    // ── Metric query methods ────────────────────────────────────────────────

    /// <summary>All metric measurements captured since this collector was created.</summary>
    public IReadOnlyList<MetricMeasurement> Measurements => _measurements.ToList();

    /// <summary>Finds all measurements for the given instrument name.</summary>
    public IReadOnlyList<MetricMeasurement> FindMeasurements(string instrumentName) =>
        _measurements.Where(m => m.InstrumentName == instrumentName).ToList();

    /// <summary>
    /// Sums all <c>long</c>/<c>int</c> measurements for a counter instrument.
    /// Use for <see cref="Counter{T}"/> assertions.
    /// </summary>
    public long SumCounter(string instrumentName) =>
        _measurements
            .Where(m => m.InstrumentName == instrumentName)
            .Sum(m => (long)m.Value);

    /// <summary>
    /// Returns all recorded values for a histogram instrument, in capture order.
    /// Use for <see cref="Histogram{T}"/> distribution assertions.
    /// </summary>
    public IReadOnlyList<double> GetHistogramValues(string instrumentName) =>
        _measurements
            .Where(m => m.InstrumentName == instrumentName)
            .Select(m => m.Value)
            .ToList();

    // ── Metric tag query ────────────────────────────────────────────────────

    /// <summary>
    /// Finds measurements matching both instrument name and a specific tag value.
    /// Bounded tag sets only (K.2 / observability-standards rule 5-6).
    /// </summary>
    public IReadOnlyList<MetricMeasurement> FindMeasurements(
        string instrumentName,
        string tagKey,
        object? tagValue) =>
        _measurements
            .Where(m => m.InstrumentName == instrumentName
                && m.Tags.Any(t => t.Key == tagKey && Equals(t.Value, tagValue)))
            .ToList();

    // ── Internal ────────────────────────────────────────────────────────────

    private void RecordMeasurement<T>(
        Instrument instrument,
        T measurement,
        ReadOnlySpan<KeyValuePair<string, object?>> tags,
        object? state) where T : struct
    {
        // Copy tags from stack-only ReadOnlySpan to heap-allocated array
        var tagsCopy = new KeyValuePair<string, object?>[tags.Length];
        tags.CopyTo(tagsCopy);

        _measurements.Add(new MetricMeasurement(
            instrument.Name,
            Convert.ToDouble(measurement),
            tagsCopy));
    }

    public void Dispose()
    {
        _activityListener.Dispose();
        _meterListener?.Dispose();
    }
}

/// <summary>
/// A single captured metric measurement with its instrument name, value, and tags.
/// Immutable record for thread-safe assertion in tests.
/// </summary>
internal sealed record MetricMeasurement(
    string InstrumentName,
    double Value,
    IReadOnlyList<KeyValuePair<string, object?>> Tags)
{
    /// <summary>Gets the value of a specific tag, or null if not present.</summary>
    public object? GetTag(string key) =>
        Tags.FirstOrDefault(t => t.Key == key).Value;
}
