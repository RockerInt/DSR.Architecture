namespace Dsr.Architecture.Application.Settings;

/// <summary>Controls logging of request payloads. Default: redacted (off).</summary>
public sealed class LoggingRedactionOptions
{
    public const string SectionName = "Application:LoggingRedaction";

    /// <summary>When true, the pipeline asks <c>IRequestSanitizer</c> to build a
    /// redacted projection of the payload and logs it. When false, only the
    /// request type name is logged.</summary>
    public bool PayloadLogging { get; init; }

    /// <summary>
    /// When true, idempotency keys are emitted VERBATIM in log events.
    /// Default is <c>false</c>: keys are hashed via SHA-256 and logged as a
    /// short fingerprint (<c>keyhash=</c>). The raw key is consumer-supplied
    /// and frequently derived from external request ids that may contain PII
    /// (email-based correlation ids, per-user opaque tokens, device serials).
    /// Opt in only in trusted, non-regulated environments.
    /// </summary>
    public bool LogRawIdempotencyKey { get; init; }
}
