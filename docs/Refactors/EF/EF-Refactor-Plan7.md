# EF Refactor Plan v7.0 — Governance & Human-Factor Resilience Layer

> **Evolution of:** [v6.0](./EF-Refactor-Plan6.md) (Antifragile Maturity Layer)
> **Based on:** [Project Review](./EF-Project-Review.md), [v3.0–v6.0](./EF-Refactor-Plan3.md)
> **Focus:** Organizational resilience, governance, knowledge scaling, anti-shortcut enforcement
> **Audience:** CTO, Tech Leads, SRE Leads
> **Team assumption:** 2–6 senior engineers

---

## Table of Contents

1. [Executive Summary](#1-executive-summary)
2. [Emergency Override Protocol](#2-emergency-override-protocol)
3. [Incident Learning Loop](#3-incident-learning-loop)
4. [Governance Model](#4-governance-model)
5. [Onboarding System](#5-onboarding-system)
6. [Anti-Shortcut Mechanisms](#6-anti-shortcut-mechanisms)
7. [Engineering Principles](#7-engineering-principles)
8. [Integration into Daily Workflow](#8-integration-into-daily-workflow)
9. [Behavioral Metrics & System Health](#9-behavioral-metrics--system-health)
10. [Feedback Signals](#10-feedback-signals)
11. [System Stabilization Protocol](#11-system-stabilization-protocol)

---

## 1. Executive Summary

Plans v3–v6 built a technically antifragile persistence layer: analyzers enforce correctness, CI gates prevent regressions, verification jobs validate production, and self-healing circuits degrade gracefully.

**None of that survives a 3 AM incident where an engineer bypasses CI to ship a hotfix.**

This plan adds the **organizational layer** — the protocols, governance, and cultural mechanisms that keep the technical safeguards intact under real-world pressure. It is deliberately lightweight: no committees, no heavyweight processes. Every mechanism either runs automatically or takes less than 15 minutes of human time.

**Core thesis:** The system's integrity depends not on preventing all human errors, but on ensuring every error is detected, logged, and converted into a permanent system improvement.

---

## 2. Emergency Override Protocol

### 2.1 When Override Is Allowed

An emergency override — bypassing analyzers, CI gates, or standard review — is permitted **only** when ALL of these conditions are true:

| Condition | Verification |
|---|---|
| Production is actively degraded (users impacted NOW) | Link to active PagerDuty/Grafana alert |
| The standard pipeline cannot deliver a fix within the SLO breach window | Documented evidence (e.g., CI queue time, failing unrelated test) |
| The fix is scoped to the immediate incident | Diff must be < 100 lines, single concern |

**Explicitly NOT allowed for:**
- Feature deadlines
- "It works on my machine" deployments
- Bypassing failing tests that are related to the change
- Performance optimizations (these are never emergencies)

### 2.2 Approval Chain

```
Team size 2–3:  Any other engineer on the team (sync approval via Slack/call)
Team size 4–6:  Tech Lead OR any 2 engineers (sync approval)
Solo/unreachable: Self-approve, BUT must notify #incidents channel BEFORE deploying
```

**Approval is synchronous.** A Slack message saying "I'm going to bypass CI" with no response is NOT approval. If no one responds within 10 minutes during an active P1, self-approval with notification is permitted.

### 2.3 Execution Steps

```
Step 1: Create incident ticket (even if skeleton — title + severity + who approved)
Step 2: Tag the commit:
        git tag -a "EMERGENCY-OVERRIDE-$(date +%Y%m%d-%H%M)" -m "Incident: <ticket-id>, Approver: <name>"
Step 3: Deploy via the override pipeline (see §2.4)
Step 4: Post in #incidents:
        "OVERRIDE DEPLOYED — <ticket-id> — <1-line description> — remediation due: <date>"
Step 5: Within 24 hours: open PR with the same change going through full CI
```

### 2.4 Override Pipeline (CI Configuration)

A separate CI workflow `deploy-emergency.yml` that:

- Runs **only** unit tests (skip integration/E2E)
- Runs **only** the persistence-critical analyzers (no style/formatting)
- Requires manual trigger with `incident-ticket-id` as input
- Logs the override event to an append-only audit log (S3/blob storage)
- Automatically creates a follow-up GitHub Issue titled `[OVERRIDE REMEDIATION] <ticket-id>` with a 72-hour deadline label

```yaml
# .github/workflows/deploy-emergency.yml (skeleton)
name: Emergency Override Deploy
on:
  workflow_dispatch:
    inputs:
      incident_ticket:
        description: 'Incident ticket ID (required)'
        required: true
      approver:
        description: 'Name of approver'
        required: true
      justification:
        description: 'Why standard pipeline cannot be used'
        required: true

jobs:
  override-deploy:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - name: Audit log
        run: |
          echo "{\"timestamp\":\"$(date -u +%FT%TZ)\",\"incident\":\"${{ inputs.incident_ticket }}\",\"approver\":\"${{ inputs.approver }}\",\"actor\":\"${{ github.actor }}\",\"justification\":\"${{ inputs.justification }}\",\"sha\":\"${{ github.sha }}\"}" >> override-audit.jsonl
          # Push to append-only storage (S3, Azure Blob, etc.)
      - name: Critical tests only
        run: dotnet test --filter "Category=Critical" --no-build
      - name: Create remediation issue
        uses: actions/github-script@v7
        with:
          script: |
            await github.rest.issues.create({
              owner: context.repo.owner,
              repo: context.repo.repo,
              title: `[OVERRIDE REMEDIATION] ${{ inputs.incident_ticket }}`,
              body: `Emergency override deployed by @${{ github.actor }}.\n\nApprover: ${{ inputs.approver }}\nJustification: ${{ inputs.justification }}\n\n**Deadline:** 72 hours from deployment.\n\n## Required actions:\n- [ ] PR with full CI passing\n- [ ] Root cause identified\n- [ ] Postmortem completed (if P1/P2)\n- [ ] System improvement committed`,
              labels: ['override-remediation', 'priority:high']
            });
```

### 2.5 Mandatory Follow-Up

| Action | Deadline | Owner |
|---|---|---|
| Full CI PR for the override change | 24 hours | Override author |
| Root cause identified | 48 hours | Override author + reviewer |
| Postmortem document (P1/P2 only) | 72 hours | Tech Lead |
| System improvement committed (test/analyzer/alert) | 1 sprint | Tech Lead assigns |

If the remediation issue is not closed within 72 hours, it auto-escalates (GitHub Action that relabels to `escalated` and pings the tech lead).

---

## 3. Incident Learning Loop

### 3.1 Incident Classification

| Severity | Definition | Response Time | Postmortem Required |
|---|---|---|---|
| **P1** | Data corruption, silent incorrect query results, complete persistence failure | 15 min acknowledge, 1 hr mitigate | Yes (full) |
| **P2** | Performance degradation > 5x baseline, partial feature unavailability | 30 min acknowledge, 4 hr mitigate | Yes (abbreviated) |
| **P3** | Degraded performance < 5x, non-critical path failure, self-healed circuit break | Next business day | No (but learning ticket required) |

### 3.2 Root Cause Categories

Every incident MUST be tagged with exactly one root cause category. This drives automatic improvement actions.

| Category | Code | Description | Example |
|---|---|---|---|
| Specification Bug | `RC-SPEC` | Spec criteria produces incorrect filter/projection | `.Where(x => x.Status == "Active")` when enum changed to int |
| EF Translation Failure | `RC-EFTX` | EF generates incorrect or suboptimal SQL from valid LINQ | Client-side evaluation of unsupported expression |
| Performance Regression | `RC-PERF` | Query latency exceeds SLO without correctness issue | Missing index after migration, N+1 from new Include |
| Infrastructure Failure | `RC-INFRA` | Database, network, connection pool, or runtime failure | Connection pool exhaustion, timeout storm |
| Concurrency/Transaction Bug | `RC-CONC` | Race condition, deadlock, lost update | Concurrent UoW commits on overlapping aggregates |
| Configuration Drift | `RC-DRIFT` | Feature flag, connection string, or EF config mismatch | Shadow mode flag left enabled in production |

### 3.3 Incident-to-Improvement Mapping

**Every incident produces at least one permanent system improvement.** This is non-negotiable.

```
RC-SPEC  → MUST produce:
             1. Regression test reproducing the incorrect result
             2. Golden spec addition to VERIFY-001 canary set (from Plan v6)
           SHOULD produce:
             - Roslyn analyzer if the pattern is generalizable

RC-EFTX  → MUST produce:
             1. Test pinning the expected SQL output for the affected expression
             2. Alert rule on client-side evaluation detection metric
           SHOULD produce:
             - EF version-specific guard in CI (if version-dependent)

RC-PERF  → MUST produce:
             1. Benchmark test with threshold for the affected query shape
             2. SLO dashboard update with new baseline
           SHOULD produce:
             - Fitness function if it's an architectural regression

RC-INFRA → MUST produce:
             1. Runbook update (or new runbook) for the failure mode
             2. Alert tuning (if alert didn't fire or fired too late)
           SHOULD produce:
             - Chaos test scenario for the failure mode

RC-CONC  → MUST produce:
             1. Concurrent integration test reproducing the race
             2. If pattern is new: analyzer detecting unguarded concurrent access
           SHOULD produce:
             - Architecture decision record on chosen concurrency strategy

RC-DRIFT → MUST produce:
             1. Fitness function validating the configuration invariant
             2. CI check that flags configuration divergence
           SHOULD produce:
             - Drift detection alert (from Plan v6 §5)
```

### 3.4 SLAs for System Improvements

| Incident Severity | Patch Deployed | Recurrence Prevention Committed |
|---|---|---|
| P1 | 4 hours | 1 sprint (max 2 weeks) |
| P2 | 24 hours | 2 sprints (max 4 weeks) |
| P3 | Next sprint | 3 sprints (max 6 weeks) |

### 3.5 Tracking

Each incident produces a **Learning Ticket** in the issue tracker:

```
Title: [LEARNING] <RC-CODE> — <1-line description>
Labels: learning, <severity>, <rc-category>
Body:
  ## Incident
  <link to incident>

  ## Root Cause
  <RC-CODE>: <description>

  ## Required Improvements
  - [ ] <MUST item 1>
  - [ ] <MUST item 2>

  ## Optional Improvements
  - [ ] <SHOULD item 1>

  ## Deadline
  <date based on SLA>
```

A monthly review (15 min, async-friendly) checks that all learning tickets within SLA are closed. Unclosed tickets block the next release if past deadline.

---

## 4. Governance Model

### 4.1 When an ADR Is Required

An Architecture Decision Record is required when a change meets **any** of these criteria:

| Trigger | Examples |
|---|---|
| New dependency added to persistence layer | New NuGet package, new EF provider |
| Repository interface contract changes | New method on `IReadRepository`, changed return type |
| Query execution strategy changes | New compilation strategy, caching policy change |
| Cross-cutting behavior added/modified | New MediatR behavior, transaction scope change |
| Performance characteristic intentionally altered | Switching from compiled to interpreted queries for a path |
| Data access pattern introduced | New aggregation type, new projection strategy |

**NOT required for:**
- Bug fixes that don't change interfaces
- Test additions
- Documentation updates
- Dependency version bumps (patch/minor)

### 4.2 ADR Format

Store in `docs/adr/` with sequential numbering:

```markdown
# ADR-NNN: <Title>

**Status:** Proposed | Accepted | Superseded by ADR-XXX
**Date:** YYYY-MM-DD
**Author:** <name>
**Reviewers:** <names>

## Context
What forces are at play? (2-3 sentences max)

## Decision
What we decided and why. (Be specific — name classes, patterns, trade-offs)

## Consequences
What becomes easier. What becomes harder. What we are explicitly accepting as risk.

## Compliance
How this decision is enforced (analyzer, test, CI gate, code review checklist item).
```

### 4.3 Approval Process

```
ADR Author  →  PR with ADR document  →  Review required from:
                                           - 1 engineer who will implement it
                                           - 1 engineer who will NOT implement it (outside perspective)
                                         Merge = Accepted
```

For teams of 2–3: both engineers review. No separate architecture board — the PR review IS the governance.

### 4.4 Referencing Decisions

- Every PR that implements an ADR links to it: `Implements ADR-NNN`
- ADRs are never deleted, only superseded
- The `docs/adr/README.md` maintains a single-line index (like a table of contents)

---

## 5. Onboarding System

### 5.1 Onboarding Checklist (Week 1–2)

```
DAY 1-2: ORIENTATION
  [ ] Read EF-Project-Review.md (architectural overview)
  [ ] Read EF-Refactor-Plan6.md §3 (Developer Playbook)
  [ ] Read this document §7 (Engineering Principles)
  [ ] Run the full test suite locally, observe what runs
  [ ] Review the CI pipeline — understand what each gate checks

DAY 3-5: GUIDED EXPLORATION
  [ ] Read 3 recent merged PRs touching persistence layer
  [ ] Identify: which analyzers fired, which tests cover the change
  [ ] Pair with a team member on a current persistence task (observe only)
  [ ] Read 2 ADRs and understand the "why" behind each decision

DAY 6-8: FIRST CONTRIBUTIONS (Safe Zone)
  [ ] Fix a documentation gap or README inconsistency
  [ ] Add a missing test for an existing specification
  [ ] Add a golden spec to the VERIFY-001 canary set

DAY 9-10: SUPERVISED CHANGE
  [ ] Implement a small, scoped persistence change (assigned by tech lead)
  [ ] Full PR process with extra review attention (tech lead must be reviewer)
  [ ] Debrief: what was surprising, what was unclear
```

### 5.2 Persistence Certification

Before an engineer can merge persistence-layer changes **without** tech lead review, they must demonstrate:

| Competency | How Demonstrated |
|---|---|
| Specification pattern fluency | Write a compound spec with Include + OrderBy + Paging that passes all analyzers |
| Query correctness verification | Explain how VERIFY-001 works; add a golden spec |
| Understanding compiled query lifecycle | Explain when compilation happens and what invalidates the cache |
| Transaction safety | Explain UoW scope, what happens on partial failure, where the boundary is |
| Observability awareness | Show where to find query metrics in Grafana; explain what a p95 spike means |
| Override protocol | Walk through the emergency override steps from memory |

**Certification is informal:** the tech lead has a 30-minute conversation covering the above. No formal test. Pass/fail is a judgment call. Expected timeline: 2–4 weeks after joining.

**Before certification:** all persistence PRs require tech lead approval.
**After certification:** standard 1-reviewer process applies.

### 5.3 Knowledge Decay Prevention

- Every ADR and runbook has a `Last-Verified` date in its header
- Quarterly (async): each team member picks 2 runbooks and verifies they are still accurate
- If a runbook is wrong, fixing it counts as a system improvement (tracked like a learning ticket)

---

## 6. Anti-Shortcut Mechanisms

### 6.1 Disabling Analyzers

| Layer | Mechanism |
|---|---|
| **Detection** | CI gate scans for `#pragma warning disable`, `<NoWarn>`, `[SuppressMessage]` targeting persistence analyzers. Grep pattern: `DSR[0-9]{3}` in suppression contexts. |
| **Enforcement** | PR fails if any persistence analyzer suppression is added without an accompanying ADR reference in the comment. Format: `// Suppressed per ADR-NNN: <reason>` |
| **Consequence** | Unauthorized suppression = PR blocked. If merged via override, auto-creates remediation ticket. |

```yaml
# In architecture-gates.yml
- name: Check analyzer suppressions
  run: |
    SUPPRESSIONS=$(grep -rn "pragma warning disable DSR\|NoWarn.*DSR\|SuppressMessage.*DSR" src/ || true)
    if [ -n "$SUPPRESSIONS" ]; then
      # Check each suppression has ADR reference
      echo "$SUPPRESSIONS" | while read line; do
        if ! echo "$line" | grep -q "ADR-[0-9]"; then
          echo "::error::Analyzer suppression without ADR reference: $line"
          exit 1
        fi
      done
    fi
```

### 6.2 Bypassing CI

| Layer | Mechanism |
|---|---|
| **Detection** | GitHub branch protection requires all status checks. `deploy-emergency.yml` is the only bypass path and it has full audit logging. |
| **Enforcement** | `main` branch: require status checks, require reviews, no force push, no deletion. No admin bypass (remove admin override in branch protection settings). |
| **Consequence** | The emergency override pipeline is the ONLY path around CI. It creates an automatic audit trail and remediation ticket. |

**Branch protection settings (non-negotiable):**

```
main:
  require_pull_request_reviews: true
  required_approving_review_count: 1
  require_status_checks: true
  required_status_checks:
    - build
    - architecture-gates
    - test-critical
  enforce_admins: true          # Even admins cannot bypass
  allow_force_pushes: false
  allow_deletions: false
```

### 6.3 Quick Hacks / Technical Debt Introduction

| Layer | Mechanism |
|---|---|
| **Detection** | Fitness functions (Plan v6 §5) run in CI and catch architectural violations. Roslyn analyzers catch pattern violations at compile time. |
| **Enforcement** | `// HACK`, `// TODO: remove`, `// TEMPORARY` comments in persistence layer trigger a CI warning. If the associated ticket is not linked, the warning becomes an error. |
| **Consequence** | Hacks with tickets are visible and tracked. Hacks without tickets are blocked. |

```yaml
- name: Check hack annotations
  run: |
    HACKS=$(grep -rn "HACK\|TEMPORARY\|TODO.*remove\|FIXME" src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ || true)
    if [ -n "$HACKS" ]; then
      echo "$HACKS" | while read line; do
        if ! echo "$line" | grep -qiE "(#[0-9]+|ADR-[0-9]+|ISSUE-[0-9]+)"; then
          echo "::error::Hack/temporary code without ticket reference: $line"
          exit 1
        fi
      done
    fi
```

### 6.4 Audit Dashboard

Maintain a lightweight monthly audit (automated via GitHub Actions cron):

```
Audit report (auto-generated, posted to #engineering):
  - Override deployments this month: N
  - Open remediation tickets past deadline: N
  - Analyzer suppressions in codebase: N (with ADR references)
  - Hack/TODO annotations in persistence layer: N (with ticket references)
  - Fitness function failures in last 30 days: N
  - Learning tickets closed / total: N/M
```

---

## 7. Engineering Principles

These seven principles govern all decisions in the persistence layer. They are ordered by priority — when principles conflict, higher-ranked principles win.

### Principle 1: No Silent Correctness Regressions

> A query that returns wrong results without an alert is worse than a query that fails loudly.

**Applied:** Every specification shape has a correctness canary. Client-side evaluation is detected and blocked. Aggregation results are cross-validated.

### Principle 2: Every Incident Produces a System Improvement

> An incident that doesn't result in a new test, analyzer, alert, or runbook is a wasted incident.

**Applied:** The learning ticket process (§3.5) is mandatory. The monthly audit (§6.4) tracks compliance. No exceptions.

### Principle 3: Every Query Must Be Observable

> If you can't see it in Grafana, it doesn't exist. If you can't trace it in Jaeger, you can't debug it.

**Applied:** All repository methods emit OpenTelemetry spans. Specification shapes are tagged. Latency, row count, and compilation status are metrics.

### Principle 4: Safeguards Are Not Optional

> Analyzers, CI gates, and fitness functions exist because past incidents proved they were necessary. Disabling them requires the same rigor as an architecture change.

**Applied:** Analyzer suppression requires ADR reference (§6.1). CI bypass requires incident ticket (§2.3). Branch protection enforces on admins (§6.2).

### Principle 5: The Simplest Correct Solution Wins

> Two parallel execution pipelines are worse than one well-tested pipeline. Abstraction for hypothetical use cases is not architecture — it is debt.

**Applied:** Consolidation over expansion (per Project Review). New abstractions require ADR justification. Code removal is celebrated.

### Principle 6: Knowledge Must Be Executable

> A design decision documented only in a wiki is a design decision waiting to be violated. Encode decisions as tests, analyzers, or fitness functions.

**Applied:** Every ADR has a "Compliance" section defining how the decision is enforced in code. Runbooks are verified quarterly.

### Principle 7: Pressure Is Not a Reason to Skip Process

> The emergency override protocol exists precisely so that shortcuts are never necessary. If the override protocol is too slow, fix the protocol — don't bypass it.

**Applied:** Override pipeline (§2.4) takes < 10 minutes. It exists so the answer to "Can I just push to main?" is always "No, use the override pipeline."

---

## 8. Integration into Daily Workflow

### 8.1 PR Workflow

```
Developer opens PR
  │
  ├── CI runs automatically:
  │     ├── Build + analyzers (including suppression check)
  │     ├── Architecture gates (fitness functions)
  │     ├── Test suite (unit + integration)
  │     └── Hack annotation check
  │
  ├── Is this a persistence-layer change?
  │     ├── Yes + author certified    → 1 reviewer required
  │     ├── Yes + author NOT certified → Tech Lead must review
  │     └── No                         → Standard review process
  │
  ├── Does this change trigger ADR requirement? (§4.1)
  │     ├── Yes → ADR must be included in PR or linked
  │     └── No  → Proceed
  │
  └── Merge → main
        └── Post-merge: deployment pipeline
```

### 8.2 CI/CD Pipeline Integration

```
Standard Pipeline (every PR):
  ┌─────────────────────────────────────────────────┐
  │ Build → Analyzers → Suppression Check →         │
  │ Architecture Gates → Tests → Hack Check → ✓/✗   │
  └─────────────────────────────────────────────────┘

Emergency Pipeline (manual trigger, incident-only):
  ┌─────────────────────────────────────────────────┐
  │ Audit Log → Critical Tests → Deploy →           │
  │ Auto-create Remediation Issue                    │
  └─────────────────────────────────────────────────┘

Monthly Audit (cron):
  ┌─────────────────────────────────────────────────┐
  │ Count overrides → Check remediation SLAs →      │
  │ Count suppressions → Count hacks →              │
  │ Post report to #engineering                      │
  └─────────────────────────────────────────────────┘
```

### 8.3 Incident Management Integration

```
Alert fires (PagerDuty/Grafana)
  │
  ├── Acknowledge within SLA (§3.1)
  ├── Mitigate (fix or circuit-break)
  │
  ├── Need to bypass CI?
  │     ├── Yes → Emergency Override Protocol (§2)
  │     └── No  → Standard PR process
  │
  ├── Classify root cause (§3.2)
  ├── Create Learning Ticket (§3.5)
  ├── Postmortem (if P1/P2)
  │
  └── Implement required improvements within SLA (§3.4)
        └── Track in monthly audit
```

### 8.4 Sprint Execution Integration

```
Sprint Planning:
  - Review open learning tickets approaching SLA deadline
  - Learning tickets past 75% of SLA automatically enter the sprint backlog
  - Override remediation tickets are always highest priority after active incidents

Sprint Review:
  - Report: learning tickets closed this sprint
  - Report: override count this sprint (target: 0)
  - Report: fitness function pass rate trend

Quarterly:
  - Runbook verification (each engineer picks 2)
  - ADR index review (are decisions still current?)
  - Onboarding checklist review (is it still accurate?)
  - Principles review (do they still reflect reality?)
```

---

## Appendix: Quick Reference Card

Print this. Pin it next to your monitor.

```
INCIDENT?
  1. Acknowledge in PagerDuty
  2. Need to bypass CI? → Use deploy-emergency.yml, NOT force-push
  3. Fix it
  4. Classify: RC-SPEC | RC-EFTX | RC-PERF | RC-INFRA | RC-CONC | RC-DRIFT
  5. Create learning ticket
  6. Every incident → at least one permanent improvement

WANT TO SUPPRESS AN ANALYZER?
  → Write an ADR first. Reference it in the suppression comment.

NEW TO THE TEAM?
  → Follow the onboarding checklist (§5.1)
  → Get certified before merging persistence changes solo (§5.2)

UNDER PRESSURE?
  → The override pipeline exists so you never need to skip process.
  → If the override pipeline is too slow, that's a P2 incident for the platform.
```

---

## 9. Behavioral Metrics & System Health

These metrics measure whether the governance system itself is working. A governance system that is not measured will silently degrade.

### 9.1 Core Metrics

| Metric | Calculation | Healthy | Degrading | Critical |
| --- | --- | --- | --- | --- |
| **Learning Ticket Creation Rate** | % of P1/P2 incidents with a learning ticket created within 48 hours | ≥ 95% | 80–94% | < 80% |
| **Remediation Closure Rate** | % of learning tickets closed within their SLA deadline (§3.4) | ≥ 85% | 70–84% | < 70% |
| **Average Remediation Age** | Mean days from learning ticket creation to closure | ≤ 10 days | 11–20 days | > 20 days |
| **Override Frequency** | Emergency overrides per calendar month (trailing 3-month average) | ≤ 1/month | 2–3/month | ≥ 4/month |
| **Override Remediation Compliance** | % of overrides with full CI PR merged within 24 hours | 100% | 80–99% | < 80% |
| **ADR Compliance** | % of PRs matching ADR triggers (§4.1) that include or link an ADR | ≥ 90% | 75–89% | < 75% |
| **Analyzer Suppression Count** | Total active suppressions in codebase (absolute number, trending) | Stable or decreasing | Increasing 1–2/quarter | Increasing ≥ 3/quarter |
| **Fitness Function Pass Rate** | % of CI runs where architecture gates pass on first attempt | ≥ 98% | 95–97% | < 95% |
| **Incident Recurrence Rate** | % of incidents sharing a root cause code with a prior incident within 6 months | ≤ 5% | 6–15% | > 15% |
| **Onboarding Certification Time** | Median days from start to persistence certification (§5.2) | ≤ 20 days | 21–30 days | > 30 days |

### 9.2 Metric Collection

| Source | Method | Frequency |
| --- | --- | --- |
| Override audit log (`override-audit.jsonl`) | GitHub Actions cron parses JSONL, emits counts | Weekly |
| Learning tickets (GitHub Issues with `learning` label) | GitHub API query: created vs closed within SLA | Weekly |
| ADR compliance | CI step cross-references PR diff paths with ADR triggers | Per PR |
| Analyzer suppressions | `grep -c` in monthly audit cron (§6.4) | Monthly |
| Fitness function pass rate | CI analytics (GitHub Actions API: conclusion per job) | Weekly |
| Incident recurrence | Compare new incident `RC-*` tag against closed incidents (last 6 months) | Per incident |

### 9.3 Health Interpretation

**Healthy system (all metrics green):**
The governance layer is functioning as designed. Incidents are rare, and when they occur, they produce improvements that prevent recurrence. Overrides are exceptional events, not routine workarounds.

**Degrading system (any metric yellow for 2+ consecutive weeks):**
The governance layer is losing effectiveness. Common causes:

- Team under sustained delivery pressure (shortcuts increasing)
- Onboarding not keeping pace with team growth
- Learning tickets treated as low-priority work
- ADR process seen as bureaucratic rather than protective

**Action:** Tech Lead raises at next sprint retrospective. Root cause must be identified and addressed within 1 sprint.

**Critical system (any metric red, or 3+ metrics yellow simultaneously):**
The governance layer is failing. The technical safeguards (Plans v3–v6) are at risk of silent degradation. See §11 (System Stabilization Protocol).

---

## 10. Feedback Signals

### 10.1 Positive Signals (What Good Looks Like)

| Signal | What It Indicates | How Detected |
| --- | --- | --- |
| Learning tickets closed ahead of SLA | Team internalizes improvement culture | Issue tracker query |
| Override count trending to zero | Pipeline is fast/reliable enough for all scenarios | Monthly audit report |
| New team members reaching certification in ≤ 15 days | Onboarding materials are effective and current | Certification log |
| Fitness functions catching regressions before code review | Automated safeguards working as designed | CI logs: gate failures on first push, pass on re-push |
| Incidents producing analyzers or fitness functions (not just tests) | Team thinks systemically, not just locally | Learning ticket review |
| ADRs referenced in team discussions naturally | Decision records are living documents, not bureaucratic artifacts | Observation (sprint retros, PR comments) |
| Engineers voluntarily updating runbooks after near-misses | Proactive safety culture | Commit history on `docs/runbooks/` |
| Decreasing ratio of P1 to P3 incidents over time | System hardening is working; failures are less severe | Incident tracker trend |

### 10.2 Negative Signals (Early Warnings)

| Signal | What It Indicates | Severity | Response |
| --- | --- | --- | --- |
| Learning tickets accumulating past SLA | Team is overloaded or doesn't value improvement work | Medium | Re-prioritize: learning tickets enter next sprint |
| Override count increasing month-over-month | Pipeline reliability or speed degrading, or pressure is overriding discipline | High | Investigate: is it pipeline problems or cultural drift? |
| Same `RC-*` code appearing in multiple incidents | Previous improvement was insufficient or not implemented | High | Escalate: re-open original learning ticket, assign senior engineer |
| Engineers asking "can we skip the ADR for this one?" | Process perceived as overhead rather than protection | Medium | Review ADR process for unnecessary friction |
| New hires taking > 30 days to certify | Onboarding materials stale or team not allocating pairing time | Low | Update onboarding checklist, schedule pairing sessions |
| Analyzer suppressions increasing without corresponding ADRs | Anti-shortcut mechanisms being circumvented | High | CI should already block this — if it's happening, the gate is broken |
| Hack/TODO annotations increasing in persistence layer | Technical debt accumulating faster than it's being resolved | Medium | Audit outstanding hack tickets, add to sprint backlog |
| Fitness function failures on `main` (post-merge) | Gate was bypassed or has a gap | Critical | Treat as P2 incident, trigger learning loop (§3) |

### 10.3 Communication Channels

| Channel | Content | Frequency | Audience |
| --- | --- | --- | --- |
| **`#engineering` Slack** | Monthly audit report (§6.4) with behavioral metrics overlay | Monthly (automated) | All engineers |
| **`#incidents` Slack** | Override notifications, remediation status | Real-time | All engineers |
| **Sprint retrospective** | Any yellow/red metrics, trends, positive signals to reinforce | Per sprint | Team |
| **Grafana dashboard: "Governance Health"** | All §9.1 metrics as time series, with threshold bands | Continuous | Tech Lead, SRE |
| **Quarterly engineering review** | 3-month trends, incident recurrence analysis, governance effectiveness score | Quarterly | CTO, Tech Leads |

### 10.4 Governance Health Score

A single composite score (0–100) for executive visibility, calculated monthly:

```
Score = (
    (learning_ticket_creation_rate × 0.15) +
    (remediation_closure_rate × 0.20) +
    (override_compliance × 0.15) +
    (adr_compliance × 0.10) +
    (fitness_pass_rate × 0.15) +
    ((1 - incident_recurrence_rate) × 0.15) +
    (override_frequency_score × 0.10)
)

Where:
  - Each component is normalized to 0–1 based on the healthy/critical thresholds
  - override_frequency_score: 1.0 if ≤ 1/month, 0.5 if 2–3/month, 0.0 if ≥ 4/month

Interpretation:
  85–100: Governance operating effectively
  70–84:  Governance under strain — review at retro
  < 70:   Governance failing — trigger System Stabilization Protocol (§11)
```

---

## 11. System Stabilization Protocol

When behavioral metrics indicate systemic governance failure, feature development is paused and system stabilization becomes the top engineering priority. This is the organizational equivalent of a circuit breaker.

### 11.1 Trigger Conditions

The System Stabilization Protocol activates when **any** of the following conditions are met:

| Trigger | Condition | Detection |
| --- | --- | --- |
| **Critical metric breach** | Any single metric in §9.1 reaches Critical (red) for 2+ consecutive weeks | Automated alert from Governance Health dashboard |
| **Multi-metric degradation** | 3 or more metrics simultaneously in Degrading (yellow) for 3+ consecutive weeks | Automated alert from Governance Health dashboard |
| **Governance Health Score** | Score drops below 70 for 2 consecutive months | Monthly score calculation |
| **Incident storm** | 3+ P1/P2 incidents in the persistence layer within a 2-week window | Incident tracker query |
| **Override cascade** | 3+ emergency overrides in a single week | Override audit log |
| **Recurrence failure** | A P1 incident recurs with the same root cause code within 3 months of the original learning ticket being closed | Incident classification review |

### 11.2 Decision Authority

| Team Size | Who Triggers | Who Approves |
| --- | --- | --- |
| 2–3 engineers | Any engineer can recommend | Both/all engineers must agree (consensus) |
| 4–6 engineers | Any engineer or automated alert | Tech Lead decides; any engineer can escalate to CTO if they disagree |
| Automated trigger | System triggers automatically | Tech Lead confirms within 24 hours, or CTO is notified |

**No single person can block stabilization when automated triggers fire.** If the Tech Lead does not confirm within 24 hours, the protocol activates by default.

### 11.3 What Happens During Stabilization

```
IMMEDIATELY (Hour 0):
  1. Post to #engineering: "STABILIZATION PROTOCOL ACTIVE — <trigger reason>"
  2. Freeze all non-critical PRs to the persistence layer
  3. Cancel or defer persistence-related feature work in current sprint

WITHIN 24 HOURS:
  4. Triage all open learning tickets — prioritize by recurrence risk
  5. Triage all open remediation tickets — close or re-plan each one
  6. Identify the root cause of the governance failure itself:
     - Is the team overloaded? (too much feature pressure)
     - Are the processes too heavy? (simplify them)
     - Are the automated checks broken? (fix the gates)
     - Has the team grown without onboarding? (certify everyone)
     - Has knowledge concentrated in one person? (spread it)

WITHIN 1 WEEK:
  7. Close or re-plan all past-SLA learning tickets
  8. Close all override remediation tickets
  9. Verify all fitness functions pass on current main
  10. Verify all analyzer suppressions have valid ADR references
  11. Run full regression suite with query correctness verification
  12. Update any stale runbooks discovered during triage

BEFORE EXITING:
  13. All §9.1 metrics must be in Healthy (green) or Degrading (yellow)
       with a documented plan to reach green within 2 sprints
  14. A postmortem on the governance failure itself must be completed
  15. At least one process improvement must be committed
       (this protocol eats its own dog food)
```

### 11.4 What Is NOT Paused

- Active incident response (P1/P2 mitigation)
- Security patches
- Bug fixes for data correctness issues
- Learning ticket implementation (this is the priority during stabilization)
- Non-persistence feature work (other teams/layers are unaffected)

### 11.5 Recovery Criteria

The System Stabilization Protocol is deactivated when **all** of the following are true:

| Criterion | Verification |
| --- | --- |
| All past-SLA learning tickets are closed or re-planned with new deadlines | Issue tracker query |
| All override remediation tickets are closed | Issue tracker query |
| Zero Critical (red) metrics | Governance Health dashboard |
| No more than 1 Degrading (yellow) metric | Governance Health dashboard |
| Governance Health Score ≥ 75 | Monthly score calculation |
| Governance failure postmortem is complete and published | `docs/postmortems/` |
| At least one process improvement from the postmortem is implemented | PR merged |

### 11.6 Anti-Abuse Safeguards

- Stabilization cannot be triggered to delay a feature deadline — the trigger conditions are objective and measurable
- Stabilization cannot last more than 2 sprints (4 weeks) — if metrics have not recovered, escalate to CTO for structural intervention (team size, scope reduction, or architecture simplification)
- Every stabilization event is logged and reviewed quarterly — if stabilizations are recurring, the governance model itself needs revision (meta-governance)

---

## Appendix B: Metrics Quick Reference

```
GOVERNANCE HEALTH — CHECK MONTHLY:

  Learning tickets created:  ≥ 95% of incidents     → GREEN
  Remediation closed in SLA: ≥ 85%                  → GREEN
  Overrides this month:      ≤ 1                     → GREEN
  Override remediation:      100% within 24 hrs      → GREEN
  ADR compliance:            ≥ 90%                   → GREEN
  Fitness pass rate:         ≥ 98%                   → GREEN
  Incident recurrence:       ≤ 5%                    → GREEN
  Governance Health Score:   ≥ 85                    → GREEN

  Any metric YELLOW for 2 weeks → raise at retro
  Any metric RED for 2 weeks    → System Stabilization Protocol (§11)
  Score < 70 for 2 months       → System Stabilization Protocol (§11)

STABILIZATION ACTIVE?
  → Close learning tickets, close remediation tickets, fix gates
  → ALL metrics must return to green/yellow before resuming features
  → Max duration: 4 weeks, then escalate to CTO
```
