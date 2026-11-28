using Confluent.Kafka;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Internal;

/// <summary>
/// Singleton-lifetime owner of the Kafka <see cref="IProducer{TKey,TValue}"/>.
/// Implements §7 lifecycle: lazy first-creation, single-flight rebuild on
/// fatal error, idempotent dispose with bounded flush. Provides a monotonic
/// <see cref="CurrentGeneration"/> so tests can observe rebuilds.
/// </summary>
internal sealed partial class KafkaProducerFactory : IDisposable
{
    private readonly IOptionsMonitor<KafkaOptions> _optionsMonitor;
    private readonly ILogger<KafkaProducerFactory> _logger;
    private readonly object _lock = new();
    private volatile IProducer<byte[], byte[]>? _current;
    private int _generation;
    private volatile bool _disposed;

    public KafkaProducerFactory(
        IOptionsMonitor<KafkaOptions> optionsMonitor,
        ILogger<KafkaProducerFactory> logger)
    {
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(logger);

        _optionsMonitor = optionsMonitor;
        _logger = logger;
    }

    /// <summary>Monotonic generation counter; increments on every successful rebuild.</summary>
    public int CurrentGeneration => Volatile.Read(ref _generation);

    /// <summary>Returns the active producer; builds one on first use or after a fault.</summary>
    public IProducer<byte[], byte[]> GetOrCreate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var snapshot = _current;
        if (snapshot is not null) return snapshot;

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_current is not null) return _current;

            var options = _optionsMonitor.Get(_optionsMonitor.CurrentValue.BusName);
            var config = KafkaConfigBuilder.BuildProducerConfig(options);
            var producer = new ProducerBuilder<byte[], byte[]>(config).Build();

            _current = producer;
            Interlocked.Increment(ref _generation);
            LogProducerStarted(_logger, options.BusName, _generation);
            return producer;
        }
    }

    /// <summary>
    /// Transitions the factory out of a fatal state produced by
    /// <paramref name="instance"/>. Compares by reference so stale callers
    /// (holding a previous generation) cannot trample a newer producer.
    /// </summary>
    public void MarkFaulted(IProducer<byte[], byte[]> instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        lock (_lock)
        {
            if (_disposed) return;
            if (_current is null || !ReferenceEquals(_current, instance))
                return;

            var faulted = _current;
            _current = null;
            Interlocked.Increment(ref _generation);
            LogProducerFatal(_logger, _generation);

            try { faulted.Dispose(); }
            catch (Exception ex)
            {
                LogProducerDisposeFailure(_logger, ex);
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;

            var producer = _current;
            _current = null;
            if (producer is null) return;

            try
            {
                var flushTimeout = _optionsMonitor.CurrentValue.ProducerFlushTimeout;
                if (flushTimeout > TimeSpan.Zero) producer.Flush(flushTimeout);
            }
            catch (Exception ex)
            {
                LogProducerDisposeFailure(_logger, ex);
            }
            finally
            {
                try { producer.Dispose(); }
                catch (Exception ex) { LogProducerDisposeFailure(_logger, ex); }
            }
        }
    }

    [LoggerMessage(EventId = 300, Level = LogLevel.Information,
        Message = "Kafka[{bus}] producer started (generation={generation})")]
    private static partial void LogProducerStarted(ILogger logger, string bus, int generation);

    [LoggerMessage(EventId = 302, Level = LogLevel.Error,
        Message = "Kafka producer marked faulted; rebuild scheduled (generation={generation})")]
    private static partial void LogProducerFatal(ILogger logger, int generation);

    [LoggerMessage(EventId = 314, Level = LogLevel.Warning,
        Message = "Kafka producer dispose/flush failed")]
    private static partial void LogProducerDisposeFailure(ILogger logger, Exception exception);
}
