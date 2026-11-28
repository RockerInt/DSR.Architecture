using System.Diagnostics.CodeAnalysis;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subjects;

/// <summary>
/// Single authoritative subject-rule contract for the NATS provider. Validates
/// that a subject conforms to the provider's transport semantics along four
/// dimensions (Macro Plan vNext+3 §1.Subject rules):
/// <list type="number">
///   <item><description>No wildcards (<c>*</c>, <c>&gt;</c>) in publish subjects.</description></item>
///   <item><description>Max token depth (dot-separated).</description></item>
///   <item><description>Reserved-character set (whitespace, control characters, ASCII-only when enabled).</description></item>
///   <item><description>Non-empty tokens (no leading, trailing, or consecutive dots).</description></item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// This type is a <strong>provider contract</strong>, not input validation. It
/// defines the valid transport semantics for NATS subjects — what the provider
/// will and will not accept as a legal subject. A single instance is
/// constructed at Phase 2 and consulted from both enforcement sites (startup
/// validation for registered mappings, and resolver invocation for dynamic
/// inputs). The single-source invariant is asserted by
/// <c>SubjectRuleSingleSourceGuard</c>.
/// </para>
/// <para>
/// Rule <em>definitions</em> are fixed here and are not configurable. Only
/// tunables (<see cref="MaxTokenDepth"/>, <see cref="AsciiOnly"/>) flow in
/// from <c>NatsOptions.Subject</c> at Phase 2 via the binding materializer.
/// This type does not import <c>NatsOptions</c>; decoupling is mandated by
/// Micro Plan vNext+6 Step 4.
/// </para>
/// <para>
/// Immutable after construction. No mutator exists at any visibility.
/// </para>
/// </remarks>
internal sealed class NatsSubjectRuleSet
{
    /// <summary>Hard ceiling on the number of dot-separated tokens.</summary>
    public int MaxTokenDepth { get; }

    /// <summary>When <c>true</c>, subjects containing non-ASCII bytes are rejected.</summary>
    public bool AsciiOnly { get; }

    /// <summary>Constructs a ruleset parameterized by the supplied startup tunables.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxTokenDepth"/> is not positive.</exception>
    public NatsSubjectRuleSet(int maxTokenDepth, bool asciiOnly)
    {
        if (maxTokenDepth <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxTokenDepth),
                maxTokenDepth,
                "MaxTokenDepth must be > 0.");
        }

        MaxTokenDepth = maxTokenDepth;
        AsciiOnly = asciiOnly;
    }

    /// <summary>
    /// Validates <paramref name="subject"/> against the ruleset in the given
    /// <paramref name="context"/>. In <see cref="SubjectContext.Publish"/>
    /// wildcards are forbidden; in <see cref="SubjectContext.Subscribe"/> they
    /// are permitted only as entire tokens, and <c>&gt;</c> only as the
    /// terminal token.
    /// </summary>
    /// <returns><c>true</c> when the subject is legal; otherwise sets <paramref name="violation"/>.</returns>
    public bool Validate(string subject, SubjectContext context, [NotNullWhen(false)] out string? violation)
    {
        // 1 — Non-empty subject.
        if (string.IsNullOrEmpty(subject))
        {
            violation = "Subject must be non-empty.";
            return false;
        }

        // 2 — ASCII-only (fail-fast before tokenizing).
        if (AsciiOnly)
        {
            foreach (var c in subject)
            {
                if (c > 0x7F)
                {
                    violation = $"Subject contains non-ASCII character '{c}' (AsciiOnly = true).";
                    return false;
                }
            }
        }

        // 3 — Tokenize on '.'. String.Split preserves empty entries so we can
        // detect leading, trailing, and consecutive dots in a single pass.
        var tokens = subject.Split('.');

        // 4 — Max token depth.
        if (tokens.Length > MaxTokenDepth)
        {
            violation = $"Subject has {tokens.Length} tokens, exceeding MaxTokenDepth = {MaxTokenDepth}.";
            return false;
        }

        // 5 — Non-empty tokens, reserved characters, wildcard rules per context.
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];

            if (token.Length == 0)
            {
                violation = "Subject contains an empty token (leading, trailing, or consecutive '.').";
                return false;
            }

            // Whitespace and control characters are reserved anywhere in the token.
            foreach (var c in token)
            {
                if (c == ' ' || c == '\t' || char.IsControl(c))
                {
                    violation = $"Subject token '{token}' contains a reserved character (whitespace or control).";
                    return false;
                }
            }

            // Wildcards must appear as whole tokens, and are context-sensitive.
            if (token == "*")
            {
                if (context == SubjectContext.Publish)
                {
                    violation = "Wildcard '*' is not permitted in publish subjects.";
                    return false;
                }
                // Subscribe: '*' is legal as a single-token wildcard at any position.
            }
            else if (token == ">")
            {
                if (context == SubjectContext.Publish)
                {
                    violation = "Wildcard '>' is not permitted in publish subjects.";
                    return false;
                }
                // Subscribe: '>' is legal only as the terminal token.
                if (i != tokens.Length - 1)
                {
                    violation = "Wildcard '>' must be the terminal token in a subscription subject.";
                    return false;
                }
            }
            else
            {
                // Token is neither exactly '*' nor exactly '>' — embedded wildcard chars are illegal regardless of context.
                if (token.Contains('*', StringComparison.Ordinal) || token.Contains('>', StringComparison.Ordinal))
                {
                    violation = $"Subject token '{token}' contains embedded '*' or '>'; wildcards may appear only as entire tokens.";
                    return false;
                }
            }
        }

        violation = null;
        return true;
    }
}

/// <summary>
/// Context in which a subject is validated. Determines whether wildcards are
/// permitted (subscribe) or forbidden (publish).
/// </summary>
internal enum SubjectContext
{
    /// <summary>Publish subject. Must not contain wildcards.</summary>
    Publish,

    /// <summary>Subscription subject. May contain <c>*</c> tokens anywhere and <c>&gt;</c> only as the terminal token.</summary>
    Subscribe,
}
