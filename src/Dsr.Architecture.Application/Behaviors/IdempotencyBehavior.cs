using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.Settings;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Persistence.Abstractions.Exceptions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Idempotency behavior. Stores and replays V2 <see cref="IResult"/>
/// payloads through <see cref="IIdempotencyStore"/>. Dispose happens exactly
/// once per reservation; contention is retried with bounded jittered
/// backoff.
/// </summary>
public sealed class IdempotencyBehavior<TRequest, TResponse>(
    IIdempotencyStore store,
    ApplicationTelemetry telemetry,
    ILogger<IdempotencyBehavior<TRequest, TResponse>> logger,
    IOptions<LoggingRedactionOptions> redactionOptions)
    : IUseCaseBehavior<TRequest, TResponse>
    where TRequest  : ICommand<TResponse>, IIdempotentCommand
    where TResponse : IResult
{
    private const int MaxAttempts = 4;
    private const int BaseDelayMs = 25;
    private const int MaxDelayMs  = 400;
    private static readonly Random Jitter = Random.Shared;

    private readonly LoggingRedactionOptions _redaction = redactionOptions.Value;

    /// <inheritdoc />
    public async Task<TResponse> HandleAsync(
        TRequest useCase,
        Func<CancellationToken, Task<TResponse>> next,
        CancellationToken cancellationToken)
    {
        var key = useCase.IdempotencyKey;
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException(
                $"{typeof(TRequest).Name}.IdempotencyKey must be non-empty.");

        var keyForLog = ProjectKeyForLog(key);

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            IIdempotencyReservation? reservation = null;
            try
            {
                reservation = await store
                    .TryBeginAsync(key, useCase.IdempotencyTtl, cancellationToken)
                    .ConfigureAwait(false);

                if (!reservation.IsOwner)
                {
                    telemetry.IdempotencyReplays.Add(1,
                        new KeyValuePair<string, object?>("name", typeof(TRequest).Name));

                    if (logger.IsEnabled(LogLevel.Information))
                        logger.LogInformation("Idempotent replay {Request} keyhash={KeyHash}.",
                            typeof(TRequest).Name, keyForLog);

                    return OutcomeResponseFactory.ForResponse<TResponse>(reservation.Existing!);
                }

                var response = await next(cancellationToken).ConfigureAwait(false);
                await reservation.CompleteAsync(response, cancellationToken).ConfigureAwait(false);
                return response;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxAttempts)
            {
                if (reservation is not null)
                {
                    await reservation.DisposeAsync().ConfigureAwait(false);
                    reservation = null;
                }

                var delay = Math.Min(BaseDelayMs * (1 << (attempt - 1)), MaxDelayMs);
                var jitterMs = Jitter.Next(0, delay);
                telemetry.IdempotencyContention.Add(1,
                    new KeyValuePair<string, object?>("name",    typeof(TRequest).Name),
                    new KeyValuePair<string, object?>("attempt", attempt));

                await Task.Delay(jitterMs, cancellationToken).ConfigureAwait(false);
                continue;
            }
            finally
            {
                if (reservation is not null)
                    await reservation.DisposeAsync().ConfigureAwait(false);
            }
        }

        throw new ConcurrencyConflictException(
            $"Idempotency key remained in-flight after {MaxAttempts} attempts.");
    }

    private string ProjectKeyForLog(string key)
    {
        if (_redaction.LogRawIdempotencyKey) return key;
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), hash);
        return Convert.ToHexString(hash[..8]);
    }
}
