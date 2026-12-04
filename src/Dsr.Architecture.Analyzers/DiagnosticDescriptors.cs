using Microsoft.CodeAnalysis;

namespace Dsr.Architecture.Analyzers;

/// <summary>
/// Canonical home for every DSR.* diagnostic id. Messages are kept short and
/// actionable; rationale lives in the HelpLinkUri targets.
/// </summary>
internal static class DiagnosticDescriptors
{
    private const string CategoryEnforcement = "DsrArchitecture.Enforcement";

    /// <summary>
    /// DSR0005 — Use-case pipeline behaviors must not reference <c>IEventPublisher</c>.
    /// Broker publication is post-commit work performed by the outbox relay.
    /// </summary>
    public static readonly DiagnosticDescriptor DSR0005_EventPublisherInBehavior = new(
        id:                 "DSR0005",
        title:              "IEventPublisher is forbidden inside use-case pipeline behavior implementations",
        messageFormat:      "Pipeline behavior '{0}' references IEventPublisher. " +
                            "External publication must happen post-commit via the outbox relay, " +
                            "never inside the use-case pipeline.",
        category:           CategoryEnforcement,
        defaultSeverity:    DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description:        "The transactional pipeline cannot publish to external brokers. " +
                            "Publishing is performed by the outbox relay after commit.",
        helpLinkUri:        "https://github.com/RockerInt/DSR.Architecture/docs/analyzers/DSR0005.md");

    /// <summary>
    /// DSR_DOM_001 — New <c>throw new DomainException(...)</c> sites are
    /// forbidden inside <c>Dsr.Architecture.Domain</c> and downstream domain
    /// assemblies. Invariants must accumulate through
    /// <c>ValidationCollector</c> and surface as an <see cref="F:Outcome"/>
    /// failure with a catalog-backed error.
    /// </summary>
    public static readonly DiagnosticDescriptor DSR_DOM_001_NoNewDomainExceptionThrow = new(
        id:                 "DSR_DOM_001",
        title:              "New DomainException throws are forbidden in Domain code",
        messageFormat:      "'{0}' throws DomainException. Accumulate invariants via ValidationCollector and return an Outcome failure carrying a catalog-backed Error.",
        category:           CategoryEnforcement,
        defaultSeverity:    DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description:        "Domain invariants must flow through the Outcome model, not exceptions. " +
                            "DomainException is reserved for genuinely unexpected failures.",
        helpLinkUri:        "https://github.com/RockerInt/DSR.Architecture/docs/Refactors/Application/ResultPlan.md");

    /// <summary>
    /// DSR_RES_001 — Consumer assemblies MUST NOT construct an
    /// <c>ErrorCode</c> inside the reserved <c>dsr.*</c> namespace.
    /// </summary>
    public static readonly DiagnosticDescriptor DSR_RES_001_ReservedErrorCodeNamespace = new(
        id:                 "DSR_RES_001",
        title:              "ErrorCode namespace 'dsr.*' is reserved for the framework",
        messageFormat:      "ErrorCode '{0}' uses the reserved 'dsr.*' namespace. Consumers must construct ErrorCode under their own namespace (e.g. 'acme.orders.cart_empty'). See ResultPlan.md.",
        category:           CategoryEnforcement,
        defaultSeverity:    DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description:        "The 'dsr.*' namespace is the framework's closed catalog. Consumer-defined codes in this namespace explode telemetry cardinality and collide with retry classification.",
        helpLinkUri:        "https://github.com/RockerInt/DSR.Architecture/docs/Refactors/Application/ResultPlan.md");

    /// <summary>
    /// DSR_RES_002 — <c>new Error(ErrorCode, ErrorCategory, ...)</c> is the
    /// only permitted construction path for <c>Error</c>; any constructor
    /// invocation that supplies a raw string code is forbidden.
    /// </summary>
    public static readonly DiagnosticDescriptor DSR_RES_002_StringErrorCodeConstruction = new(
        id:                 "DSR_RES_002",
        title:              "Error must be constructed with a catalog ErrorCode, not a raw string",
        messageFormat:      "Error '{0}' is being constructed with a raw string code. Use ErrorCatalog.* or a consumer-owned ErrorCode instance. See ResultPlan.md.",
        category:           CategoryEnforcement,
        defaultSeverity:    DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description:        "Raw string codes fragment the catalog and break the retry classifier. Construct Error with a typed ErrorCode.",
        helpLinkUri:        "https://github.com/RockerInt/DSR.Architecture/docs/Refactors/Application/ResultPlan.md");

    public static readonly DiagnosticDescriptor DSR0007_DispatcherBoundary = new(
        id:                 "DSR0007",
        title:              "IDomainEventDispatcher must only touch outbox/domain/System types",
        messageFormat:      "IDomainEventDispatcher '{0}' references disallowed type '{1}'. " +
                            "Dispatcher implementations may only use IOutboxWriter, domain events, and System types — " +
                            "never IEventPublisher or broker SDKs.",
        category:           CategoryEnforcement,
        defaultSeverity:    DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description:        "IDomainEventDispatcher writes to the outbox ONLY — inside the UoW transaction. " +
                            "External publication happens after commit via the outbox relay.",
        helpLinkUri:        "https://github.com/RockerInt/DSR.Architecture/docs/analyzers/DSR0007.md");
}
