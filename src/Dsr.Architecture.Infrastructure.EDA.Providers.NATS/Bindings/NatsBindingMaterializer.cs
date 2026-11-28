using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;

/// <summary>
/// Phase 2 deterministic transformation: given validated options, a resolved
/// <see cref="NatsCapabilitySet"/>, a closed set of publish and subscription
/// declarations, and the per-kind factories, produces the frozen
/// <see cref="NatsTransportBindings"/> registry together with the opaque
/// <see cref="NatsConnectionDescriptor"/>. Sole producer of both artifacts
/// across the provider (Micro Plan vNext+6 §Binding Materialization,
/// vNext+7 Patch 2, vNext+8 Patch 2).
/// </summary>
/// <remarks>
/// <para>
/// Deterministic over fully-materialized inputs: no I/O, no time, no
/// randomness, no DI container or global-registry access. Inputs MUST be
/// fully materialized before invocation.
/// </para>
/// <para>
/// Normalization is localized here: the connection descriptor is fully
/// computed from the options snapshot (endpoint parsing, TLS mode mapping,
/// credentials mode mapping) and handed out only as a frozen value object.
/// </para>
/// <para>
/// Key-space closure is enforced at Phase 2: duplicate declaration keys and
/// factory-returned <see langword="null"/> artifacts each raise with a
/// diagnostic naming the offending key (vNext+8 Patch 2). Missing keys
/// cannot surface at runtime.
/// </para>
/// </remarks>
internal static class NatsBindingMaterializer
{
    /// <summary>
    /// Materializes the frozen bindings and the connection descriptor.
    /// Invoked exactly once per registration by the startup orchestrator.
    /// </summary>
    public static (NatsTransportBindings Bindings, NatsConnectionDescriptor Descriptor) Materialize(
        NatsTransportMode mode,
        NatsOptions options,
        NatsCapabilitySet capabilities,
        IReadOnlyCollection<PublishMappingDeclaration> publishDeclarations,
        IReadOnlyCollection<SubscriptionDeclaration> subscriptionDeclarations,
        IPublisherFactory publisherFactory,
        ISubscriptionFactory subscriptionFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(publishDeclarations);
        ArgumentNullException.ThrowIfNull(subscriptionDeclarations);
        ArgumentNullException.ThrowIfNull(publisherFactory);
        ArgumentNullException.ThrowIfNull(subscriptionFactory);

        // 1. Build the connection descriptor (fully normalized, no deferred values).
        var descriptor = BuildDescriptor(options);

        // 2. Detect duplicate keys in either key space. Duplicates are Phase 2 failures
        //    with named diagnostics (vNext+8 Patch 2).
        EnsureKeysAreUnique(publishDeclarations.Select(d => d.Key), "publish");
        EnsureKeysAreUnique(subscriptionDeclarations.Select(d => d.Key), "subscription");

        // 3. Materialize publishers per declaration. Factory returning null is a
        //    Phase 2 failure — the key space must be closed here.
        var publishers = new Dictionary<string, IEventPublisher>(StringComparer.Ordinal);
        foreach (var declaration in publishDeclarations)
        {
            var publisher = publisherFactory.Create(declaration, mode, descriptor)
                ?? throw new InvalidOperationException(
                    $"NATS binding materialization failed: publisher factory returned null for mapping key '{declaration.Key}'. " +
                    "The binding key space must be closed at Phase 2 (vNext+8 Patch 2).");
            publishers.Add(declaration.Key, publisher);
        }

        // 4. Materialize subscriptions per declaration. Same Phase 2 discipline.
        var subscriptions = new Dictionary<string, IBoundSubscription>(StringComparer.Ordinal);
        foreach (var declaration in subscriptionDeclarations)
        {
            var subscription = subscriptionFactory.Create(declaration, mode, descriptor)
                ?? throw new InvalidOperationException(
                    $"NATS binding materialization failed: subscription factory returned null for subscription key '{declaration.Key}'. " +
                    "The binding key space must be closed at Phase 2 (vNext+8 Patch 2).");
            subscriptions.Add(declaration.Key, subscription);
        }

        // 5. Freeze into the bindings registry. Any further mutation is structurally impossible.
        var bindings = new NatsTransportBindings(publishers, subscriptions);
        return (bindings, descriptor);
    }

    // ── Descriptor normalization ─────────────────────────────────────────

    private static NatsConnectionDescriptor BuildDescriptor(NatsOptions options)
    {
        // Endpoints: parse the comma-separated Servers string into a frozen IReadOnlyList.
        // Phase 1 validator has already rejected empty/invalid URLs, so we can split trivially.
        var endpoints = options.Servers
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new NatsConnectionDescriptor
        {
            Endpoints = Array.AsReadOnly(endpoints),
            ClientName = options.ClientName,
            ConnectionTimeout = options.ConnectionTimeout,
            ReconnectWait = options.ReconnectWait,
            MaxReconnects = options.MaxReconnects,
            RequestTimeout = options.RequestTimeout,
            Tls = new NatsConnectionTls
            {
                Mode = MapTlsMode(options.Security.TlsMode),
                CaFile = options.Security.CaFile,
                CertFile = options.Security.CertFile,
                KeyFile = options.Security.KeyFile,
                KeyPassword = options.Security.KeyPassword,
            },
            Credentials = new NatsConnectionCredentials
            {
                Mode = MapCredentialsMode(options.Security.CredentialsMode),
                Username = options.Security.Username,
                Password = options.Security.Password,
                CredentialsFile = options.Security.CredentialsFile,
                Nkey = options.Security.Nkey,
                NkeySeed = options.Security.NkeySeed,
                Jwt = options.Security.Jwt,
            },
        };
    }

    private static NatsConnectionTlsMode MapTlsMode(NatsTlsMode mode) =>
        mode switch
        {
            NatsTlsMode.None => NatsConnectionTlsMode.None,
            NatsTlsMode.Required => NatsConnectionTlsMode.Required,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, $"Unknown TLS mode: {mode}."),
        };

    private static NatsConnectionCredentialsMode MapCredentialsMode(NatsCredentialsMode mode) =>
        mode switch
        {
            NatsCredentialsMode.None => NatsConnectionCredentialsMode.None,
            NatsCredentialsMode.UsernamePassword => NatsConnectionCredentialsMode.UsernamePassword,
            NatsCredentialsMode.CredentialsFile => NatsConnectionCredentialsMode.CredentialsFile,
            NatsCredentialsMode.Nkey => NatsConnectionCredentialsMode.Nkey,
            NatsCredentialsMode.JwtAndSeed => NatsConnectionCredentialsMode.JwtAndSeed,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, $"Unknown credentials mode: {mode}."),
        };

    private static void EnsureKeysAreUnique(IEnumerable<string> keys, string label)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (!seen.Add(key))
            {
                throw new InvalidOperationException(
                    $"NATS binding materialization failed: duplicate {label} key '{key}'. " +
                    "The binding key space must be unique (vNext+8 Patch 2).");
            }
        }
    }
}
