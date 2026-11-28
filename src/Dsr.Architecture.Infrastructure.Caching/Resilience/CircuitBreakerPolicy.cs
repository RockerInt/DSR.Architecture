// Dsr.Architecture.Infrastructure.Caching/Resilience/CircuitBreakerPolicy.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Caching.Resilience;

/// <summary>
/// Circuit breaker implementation for cache operations.
/// Opens the circuit after consecutive failures to prevent cascading failures.
/// </summary>
public class CircuitBreakerPolicy
{
    private readonly int _failureThreshold;
    private readonly TimeSpan _breakerDuration;
    private readonly int _recoveryThreshold;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger? _logger;
    private readonly object _lock = new();

    private CircuitState _state;
    private int _failureCount;
    private int _successCount;
    private DateTimeOffset _openedAt;

    public CircuitState State
    {
        get
        {
            lock (_lock)
            {
                if (_state is CircuitState.Open && _timeProvider.GetUtcNow() - _openedAt >= _breakerDuration)
                {
                    TransitionTo(CircuitState.HalfOpen);
                }
                return _state;
            }
        }
    }

    public CircuitBreakerPolicy(
        int failureThreshold,
        TimeSpan breakerDuration,
        int recoveryThreshold = 2,
        TimeProvider? timeProvider = null,
        ILogger? logger = null)
    {
        _failureThreshold = failureThreshold;
        _breakerDuration = breakerDuration;
        _recoveryThreshold = recoveryThreshold;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger;
        _state = CircuitState.Closed;
    }

    public bool IsOpen => State == CircuitState.Open;

    public void RecordSuccess()
    {
        lock (_lock)
        {
            if (_state == CircuitState.HalfOpen)
            {
                _successCount++;
                if (_successCount >= _recoveryThreshold)
                {
                    Reset();
                }
            }
            else if (_state == CircuitState.Open)
            {
                // Recovery detected — transition back to closed
                Reset();
            }
            else
            {
                _failureCount = 0;
            }
        }
        _logger?.LogTrace("Circuit breaker success: state={State}, failures={Failures}, successes={Successes}",
            State, _failureCount, _successCount);
    }

    public void RecordFailure()
    {
        lock (_lock)
        {
            if (_state == CircuitState.HalfOpen)
            {
                TransitionTo(CircuitState.Open);
            }
            else
            {
                _failureCount++;
                if (_failureCount >= _failureThreshold)
                {
                    _logger?.LogWarning(
                        "Circuit breaker opening after {FailureCount} consecutive failures",
                        _failureCount);
                    TransitionTo(CircuitState.Open);
                }
            }
        }
    }

    private void TransitionTo(CircuitState newState)
    {
        _state = newState;
        if (newState == CircuitState.Open)
        {
            _openedAt = _timeProvider.GetUtcNow();
            _successCount = 0;
        }
        else if (newState == CircuitState.Closed)
        {
            Reset();
        }
    }

    private void Reset()
    {
        _state = CircuitState.Closed;
        _failureCount = 0;
        _successCount = 0;
    }
}
