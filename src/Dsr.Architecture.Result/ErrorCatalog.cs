namespace Dsr.Architecture.Result;

/// <summary>
/// Ratified Phase 1 catalog of framework-owned <see cref="ErrorCode"/>
/// instances. Adding to this catalog requires ARCHITECT sign-off and an
/// ADR; removals are treated as breaking changes (ApiCompat major).
/// </summary>
public static class ErrorCatalog
{
    // --- persistence ------------------------------------------------------
    public static readonly ErrorCode PersistenceConcurrency     = new("dsr.persistence", "concurrency");
    public static readonly ErrorCode PersistenceUniqueViolation = new("dsr.persistence", "unique_violation");
    public static readonly ErrorCode PersistenceTransient       = new("dsr.persistence", "transient");
    public static readonly ErrorCode PersistenceUnknown         = new("dsr.persistence", "unknown");

    // --- specification translation ---------------------------------------
    public static readonly ErrorCode SpecTranslationFailed      = new("dsr.spec", "translation_failed");

    // --- application -----------------------------------------------------
    public static readonly ErrorCode ValidationFailed           = new("dsr.validation", "failed");
    public static readonly ErrorCode AuthzUnauthorized          = new("dsr.authz", "unauthorized");
    public static readonly ErrorCode AuthzForbidden             = new("dsr.authz", "forbidden");
    public static readonly ErrorCode ResourceNotFound           = new("dsr.resource", "not_found");
    public static readonly ErrorCode BusinessRuleViolated       = new("dsr.business_rule", "violated");

    // --- integration -----------------------------------------------------
    public static readonly ErrorCode IntegrationUpstreamError   = new("dsr.integration", "upstream_error");

    // --- critical --------------------------------------------------------
    public static readonly ErrorCode CriticalUnknown            = new("dsr.critical", "unknown");

    /// <summary>Prefix reserved for framework-owned codes. Consumers MUST use their own namespace.</summary>
    public const string ReservedNamespacePrefix = "dsr.";
}
