using System.Diagnostics.CodeAnalysis;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subjects;

/// <summary>
/// Thin adapter over <see cref="NatsSubjectRuleSet"/>. Applied at the two
/// enforcement sites defined by Macro Plan vNext+3 §Subject rules:
/// <list type="bullet">
///   <item><description>startup validation for all registered mappings, and</description></item>
///   <item><description>resolver invocation for dynamic inputs.</description></item>
/// </list>
/// Contains <strong>no local rule logic</strong> — every decision delegates to
/// <see cref="NatsSubjectRuleSet.Validate"/>. The single-source invariant is
/// asserted by <c>SubjectRuleSingleSourceGuard</c> (Micro Plan vNext+6 Step 5).
/// </summary>
/// <remarks>
/// <para>
/// The enforcer is the only runtime entry point to subject validation. Callers
/// choose between a <c>Try*</c> variant (for callers that aggregate diagnostics)
/// and an <c>Enforce*</c> variant (for fail-fast runtime paths). Both pairs
/// are pure delegations; they differ only in how the violation is surfaced.
/// </para>
/// <para>
/// <see cref="RuleSet"/> exposes the bound ruleset instance so callers and
/// guard tests can verify reference equality across enforcement sites.
/// </para>
/// </remarks>
internal sealed class NatsSubjectRuleEnforcer
{
    private readonly NatsSubjectRuleSet _rules;

    /// <summary>Constructs an enforcer bound to <paramref name="rules"/> for its lifetime.</summary>
    public NatsSubjectRuleEnforcer(NatsSubjectRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
    }

    /// <summary>The ruleset instance this enforcer is bound to. Enables reference-equality assertions by the single-source guard.</summary>
    public NatsSubjectRuleSet RuleSet => _rules;

    /// <summary>Pure delegation to <see cref="NatsSubjectRuleSet.Validate"/> with <see cref="SubjectContext.Publish"/>.</summary>
    public bool TryEnforcePublish(string subject, [NotNullWhen(false)] out string? violation)
        => _rules.Validate(subject, SubjectContext.Publish, out violation);

    /// <summary>Pure delegation to <see cref="NatsSubjectRuleSet.Validate"/> with <see cref="SubjectContext.Subscribe"/>.</summary>
    public bool TryEnforceSubscription(string subject, [NotNullWhen(false)] out string? violation)
        => _rules.Validate(subject, SubjectContext.Subscribe, out violation);

    /// <summary>Throwing variant of <see cref="TryEnforcePublish"/>. Intended for runtime publish-path callers.</summary>
    /// <exception cref="ArgumentException">Subject violates the rule contract for publish.</exception>
    public void EnforcePublish(string subject)
    {
        if (!_rules.Validate(subject, SubjectContext.Publish, out var violation))
        {
            throw new ArgumentException(violation, nameof(subject));
        }
    }

    /// <summary>Throwing variant of <see cref="TryEnforceSubscription"/>. Intended for subscription-lifecycle callers.</summary>
    /// <exception cref="ArgumentException">Subject violates the rule contract for subscription.</exception>
    public void EnforceSubscription(string subject)
    {
        if (!_rules.Validate(subject, SubjectContext.Subscribe, out var violation))
        {
            throw new ArgumentException(violation, nameof(subject));
        }
    }
}
