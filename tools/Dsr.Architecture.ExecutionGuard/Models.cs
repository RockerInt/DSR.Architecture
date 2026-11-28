namespace Dsr.Architecture.ExecutionGuard;

/// <summary>
/// Reason codes are a closed enumeration. The IEG verdict is the
/// multiset of failing codes; two runs on identical inputs MUST yield
/// identical multisets.
///
/// CORRECTION over spec §2 Decision 3: added IEG_INFRA_WORKSPACE_LOAD
/// (workspace load failure is fail-closed but the original spec had no
/// reason code for it — a mute failure is the very thing the spec
/// forbids), IEG_MAP_AMBIGUOUS (multiple equally-confident candidates
/// in different test projects — surface, do not auto-pick), and
/// IEG_QLT_EXPRESSION_BODY (Q1 in the original spec rejected
/// expression-bodied test methods as "empty" when they may be valid).
/// </summary>
public enum ReasonCode
{
    IEG_MAP_LOW_CONFIDENCE,
    IEG_MAP_NO_SYMBOL_EDGE,
    IEG_MAP_NO_TEST_FOUND,
    IEG_MAP_AMBIGUOUS,
    IEG_QLT_NO_ASSERTION,
    IEG_QLT_EMPTY_BODY,
    IEG_QLT_TRIVIAL,
    IEG_QLT_NOT_TOUCHING_DIFF,
    IEG_EXEC_TEST_FAILED,
    IEG_EXEC_BUILD_FAILED,
    IEG_EXEC_TIMEOUT,
    IEG_AUDIT_FORBIDDEN_PATTERN,
    IEG_AUDIT_LAYER_BREACH,
    IEG_AUDIT_NAMING,
    IEG_INFRA_WORKSPACE_LOAD
}

/// <summary>
/// Six evidence signals (E1–E6) plus E5b (transitive symbol reach).
///
/// CORRECTION: spec §5.2.3 E5 is direct symbol reference only, which
/// fails for indirect calls (test → factory → SUT). E5b adds bounded
/// transitive reach (depth ≤ 2) at half weight. Without E5b, well-tested
/// code that goes through a small adapter would falsely fail mapping.
/// </summary>
public enum EvidenceSignal
{
    E1_NamespaceCorrelation,
    E2_ClassNameSymmetry,
    E3_ProjectPairConvention,
    E4_TestFrameworkAttribute,
    E5_DirectSymbolReference,
    E5b_TransitiveSymbolReach,
    E6_UsingImport
}

public static class EvidenceWeights
{
    // Weights from spec §5.2.4 + new E5b at half-weight of E5.
    public static double Of(EvidenceSignal s) => s switch
    {
        EvidenceSignal.E1_NamespaceCorrelation    => 0.25,
        EvidenceSignal.E2_ClassNameSymmetry       => 0.20,
        EvidenceSignal.E3_ProjectPairConvention   => 0.15,
        EvidenceSignal.E4_TestFrameworkAttribute  => 0.05,
        EvidenceSignal.E5_DirectSymbolReference   => 0.25,
        EvidenceSignal.E5b_TransitiveSymbolReach  => 0.125,
        EvidenceSignal.E6_UsingImport             => 0.10,
        _ => 0.0
    };

    public const double MappingThreshold = 0.60;
}

public sealed record MappingResult(
    string SourceFile,
    IReadOnlyList<string> MappedTests,
    double Confidence,
    IReadOnlyList<EvidenceSignal> Signals,
    IReadOnlyList<string> CoverageEvidence,
    bool Mapped,
    IReadOnlyList<ReasonCode> FailureReasons);

public sealed record QualityFinding(
    string TestFile,
    string TestMethod,
    ReasonCode Reason,
    string Detail);

public sealed record ExecutionResult(
    int TestsRun,
    int Passed,
    int Failed,
    long DurationMs,
    bool BuildOk,
    bool TimedOut,
    IReadOnlyList<string> FailedTests);

public sealed record AuditViolation(
    string RuleId,
    string Description,
    string File,
    string Severity);

public sealed record AuditResult(
    bool Pass,
    IReadOnlyList<AuditViolation> Violations);

public sealed record Verdict(
    string Result, // "PASS" or "FAIL"
    IReadOnlyList<ReasonCode> ReasonCodes,
    IReadOnlyList<MappingResult> Mappings,
    IReadOnlyList<QualityFinding> QualityFindings,
    ExecutionResult Execution,
    AuditResult Audit,
    string CommitHash,
    string ProjectSetHash);
