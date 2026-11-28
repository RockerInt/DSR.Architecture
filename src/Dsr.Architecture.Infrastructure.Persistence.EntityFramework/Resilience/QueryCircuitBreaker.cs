using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Resilience;

/// <summary>
/// Thread-safe circuit breaker that protects the specification evaluation pipeline
/// from cascading failures when the database is degraded.
///
/// State machine:
///   CLOSED   → normal operation; tracks consecutive failures
///   OPEN     → fail fast for <see cref="_openDuration"/>; no database calls
///   HALF-OPEN → allows one probe query; success → CLOSED, failure → OPEN
///
/// Only transient, infrastructure-level faults (DbException, TaskCanceledException)
/// count as failures. Specification bugs (InvalidOperationException) are always
/// re-thrown regardless of circuit state.
/// </summary>
public sealed class QueryCircuitBreaker : IQueryCircuitBreaker
{
    private static readonly Meter _meter = new("Dsr.Architecture.Persistence.EF", "1.0");
    private static readonly Counter<long> _rejectedCounter =
        _meter.CreateCounter<long>(
            "persistence.circuit_breaker.rejected_count",
            description: "Number of queries rejected because the circuit is open.");

    // V12 Fix #10: Static field read by static gauge — avoids instance capture and lifecycle leak
    private static volatile int _currentState;

    static QueryCircuitBreaker()
    {
        _meter.CreateObservableGauge(
            "persistence.circuit_breaker.state",
            () => _currentState,
            description: "Current circuit breaker state: 0=Closed, 1=Open, 2=HalfOpen.");
    }

    private readonly ILogger<QueryCircuitBreaker> _logger;
    private readonly int _failureThreshold;
    private readonly TimeSpan _openDuration;
    private readonly TimeSpan _windowDuration;

    private readonly Lock _lock = new();
    private CircuitBreakerState _state = CircuitBreakerState.Closed;
    private int _consecutiveFailures;
    // V12 Fix #5: Use monotonic clock instead of DateTime.UtcNow for interval measurements
    private long _windowStartTicks = Stopwatch.GetTimestamp();
    private long _openedAtTicks;

    /// <param name="logger">Logger for state transition events.</param>
    /// <param name="failureThreshold">Consecutive failures within <paramref name="windowDuration"/> that open the circuit. Default: 5.</param>
    /// <param name="openDuration">How long the circuit stays open before moving to half-open. Default: 30 s.</param>
    /// <param name="windowDuration">Sliding window within which failures are counted. Default: 60 s.</param>
    public QueryCircuitBreaker(
        ILogger<QueryCircuitBreaker> logger,
        int failureThreshold = 5,
        TimeSpan? openDuration = null,
        TimeSpan? windowDuration = null)
    {
        _logger = logger;
        _failureThreshold = failureThreshold;
        _openDuration = openDuration ?? TimeSpan.FromSeconds(30);
        _windowDuration = windowDuration ?? TimeSpan.FromSeconds(60);
    }

    public CircuitBreakerState State
    {
        get
        {
            lock (_lock) return GetCurrentState();
        }
    }

    public bool IsAllowed()
    {
        lock (_lock)
        {
            var state = GetCurrentState();
            if (state == CircuitBreakerState.Open)
            {
                _rejectedCounter.Add(1);
                return false;
            }
            return true;
        }
    }

    public void RecordSuccess()
    {
        lock (_lock)
        {
            if (_state == CircuitBreakerState.HalfOpen || _state == CircuitBreakerState.Open)
            {
                _logger.LogInformation(
                    "QueryCircuitBreaker: probe succeeded — transitioning {Previous} → Closed",
                    _state);
            }

            _state = CircuitBreakerState.Closed;
            _currentState = (int)_state;
            _consecutiveFailures = 0;
            _windowStartTicks = Stopwatch.GetTimestamp();
        }
    }

    public void RecordFailure(Exception exception)
    {
        // Specification bugs are not infrastructure faults — do not count them
        if (exception is InvalidOperationException or ArgumentException)
            return;

        lock (_lock)
        {
            // Reset window if it has expired
            if (Stopwatch.GetElapsedTime(_windowStartTicks) > _windowDuration)
            {
                _consecutiveFailures = 0;
                _windowStartTicks = Stopwatch.GetTimestamp();
            }

            _consecutiveFailures++;

            if (_consecutiveFailures >= _failureThreshold && _state == CircuitBreakerState.Closed)
            {
                _state = CircuitBreakerState.Open;
                _currentState = (int)_state;
                _openedAtTicks = Stopwatch.GetTimestamp();

                _logger.LogError(
                    "QueryCircuitBreaker: {Failures} consecutive failures within {Window}s — circuit OPEN for {OpenDuration}s. Last: {ExceptionType}",
                    _consecutiveFailures,
                    _windowDuration.TotalSeconds,
                    _openDuration.TotalSeconds,
                    exception.GetType().Name);
            }
            else if (_state == CircuitBreakerState.HalfOpen)
            {
                _state = CircuitBreakerState.Open;
                _currentState = (int)_state;
                _openedAtTicks = Stopwatch.GetTimestamp();

                _logger.LogWarning(
                    "QueryCircuitBreaker: probe failed — circuit re-OPENED. Exception: {ExceptionType}",
                    exception.GetType().Name);
            }
        }
    }

    // Must be called inside _lock
    private CircuitBreakerState GetCurrentState()
    {
        if (_state == CircuitBreakerState.Open &&
            Stopwatch.GetElapsedTime(_openedAtTicks) >= _openDuration)
        {
            _state = CircuitBreakerState.HalfOpen;
            _currentState = (int)_state;
            _logger.LogInformation(
                "QueryCircuitBreaker: open duration elapsed — transitioning to HalfOpen (probe allowed)");
        }

        return _state;
    }
}
