using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;

/// <summary>
/// Phase-3 pure runtime executor owning the NATS connection lifecycle.
/// Establishes, maintains, and gracefully closes the connection described by
/// an immutable <see cref="NatsConnectionDescriptor"/>.
/// </summary>
/// <remarks>
/// <para>
/// Contract (Macro Plan v3 §1 consumer lifecycle separation; Step 14 constraints):
/// <list type="bullet">
///   <item><description>Constructor accepts <see cref="NatsConnectionDescriptor"/> only — no <c>NatsOptions</c>, no <c>NatsTransportBindings</c>, no DI container, no <c>IOptions&lt;&gt;</c>.</description></item>
///   <item><description>Descriptor branching is localized to the constructor and its private helpers (<c>BuildNatsOpts</c>, <c>BuildTlsOpts</c>, <c>BuildAuthOpts</c>). All other members are descriptor-oblivious.</description></item>
///   <item><description>Runtime methods branch only on connection-lifecycle state, retry counters, cancellation tokens, and transport exceptions.</description></item>
///   <item><description>No upward coupling: this type does not know about subjects, subscriptions, or handlers.</description></item>
///   <item><description>Deterministic lifecycle timing is achieved by overriding <see cref="TimeProvider"/> via the init-only property.</description></item>
/// </list>
/// </para>
/// <para>
/// The constructor eagerly transforms the descriptor into a <see cref="NatsOpts"/>
/// value. Once that transformation completes the descriptor is not re-read.
/// This draws a hard one-time compilation boundary between configuration
/// interpretation (constructor scope) and runtime execution (all other
/// members), enforced statically by
/// <c>ConnectionManagerPureExecutorGuard</c>.
/// </para>
/// </remarks>
internal sealed class NatsConnectionManager : IAsyncDisposable
{
    private readonly NatsOpts _opts;
    private NatsConnection? _connection;
    private int _disposed; // 0 = live, 1 = disposed

    /// <summary>
    /// Deterministic clock source. Defaults to <see cref="System.TimeProvider.System"/>;
    /// override via object initializer to inject a <c>FakeTimeProvider</c> in tests.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = System.TimeProvider.System;

    /// <summary>Structural logger; defaults to a silent sink for production ergonomics.</summary>
    public ILogger<NatsConnectionManager> Logger { get; init; } = NullLogger<NatsConnectionManager>.Instance;

    /// <summary>
    /// Constructs the manager from a fully-resolved connection descriptor.
    /// All descriptor interpretation happens here and in private helpers.
    /// </summary>
    public NatsConnectionManager(NatsConnectionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        _opts = BuildNatsOpts(descriptor);
    }

    /// <summary>
    /// Idempotently establishes the connection. Branches only on lifecycle
    /// state (existing connection, disposed flag). Does not read descriptor fields.
    /// </summary>
    public async ValueTask ConnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (_connection is not null)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        var conn = new NatsConnection(_opts);
        try
        {
            await conn.ConnectAsync().ConfigureAwait(false);
        }
        catch
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        _connection = conn;
        Logger.LogInformation("NATS connection opened.");
    }

    /// <summary>
    /// Gracefully closes the connection if one is live. Safe to call from any
    /// lifecycle state; idempotent. Does not read descriptor fields.
    /// </summary>
    public async ValueTask CloseAsync(CancellationToken cancellationToken = default)
    {
        var conn = Interlocked.Exchange(ref _connection, null);
        if (conn is null)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            Logger.LogInformation("NATS connection closed.");
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Error while closing NATS connection.");
            throw;
        }
    }

    /// <summary>
    /// Disposes the manager and the underlying connection. Idempotent.
    /// Does not read descriptor fields.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await CloseAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Exposes the current underlying connection for publisher / subscription
    /// factories produced at Phase 2. Intentionally returns the raw handle —
    /// the caller is one of the allow-listed factories, not hot-path code.
    /// </summary>
    internal NatsConnection? Connection => _connection;

    private void ThrowIfDisposed()
    {
        if (_disposed == 1)
        {
            throw new ObjectDisposedException(nameof(NatsConnectionManager));
        }
    }

    // ── Constructor-scope helpers. Descriptor branching is localized below. ─
    // These are the only members permitted to branch on descriptor fields.
    // `ConnectionManagerPureExecutorGuard` enforces this contract statically.

    private static NatsOpts BuildNatsOpts(NatsConnectionDescriptor descriptor) =>
        NatsOpts.Default with
        {
            Url = string.Join(",", descriptor.Endpoints),
            Name = descriptor.ClientName ?? string.Empty,
            ConnectTimeout = descriptor.ConnectionTimeout,
            RequestTimeout = descriptor.RequestTimeout,
            ReconnectWaitMin = descriptor.ReconnectWait,
            ReconnectWaitMax = descriptor.ReconnectWait,
            MaxReconnectRetry = descriptor.MaxReconnects,
            TlsOpts = BuildTlsOpts(descriptor.Tls),
            AuthOpts = BuildAuthOpts(descriptor.Credentials),
        };

    private static NatsTlsOpts BuildTlsOpts(NatsConnectionTls tls) =>
        tls.Mode switch
        {
            NatsConnectionTlsMode.None => NatsTlsOpts.Default,
            NatsConnectionTlsMode.Required => new NatsTlsOpts
            {
                Mode = TlsMode.Require,
                CaFile = tls.CaFile,
                CertFile = tls.CertFile,
                KeyFile = tls.KeyFile,
            },
            _ => throw new InvalidOperationException(
                $"Unknown NatsConnectionTlsMode value '{tls.Mode}'."),
        };

    private static NatsAuthOpts BuildAuthOpts(NatsConnectionCredentials creds) =>
        creds.Mode switch
        {
            NatsConnectionCredentialsMode.None => NatsAuthOpts.Default,
            NatsConnectionCredentialsMode.UsernamePassword => new NatsAuthOpts
            {
                Username = creds.Username,
                Password = creds.Password,
            },
            NatsConnectionCredentialsMode.CredentialsFile => new NatsAuthOpts
            {
                CredsFile = creds.CredentialsFile,
            },
            NatsConnectionCredentialsMode.Nkey => new NatsAuthOpts
            {
                NKeyFile = creds.Nkey,
                Seed = creds.NkeySeed,
            },
            NatsConnectionCredentialsMode.JwtAndSeed => new NatsAuthOpts
            {
                Jwt = creds.Jwt,
                Seed = creds.NkeySeed,
            },
            _ => throw new InvalidOperationException(
                $"Unknown NatsConnectionCredentialsMode value '{creds.Mode}'."),
        };
}
