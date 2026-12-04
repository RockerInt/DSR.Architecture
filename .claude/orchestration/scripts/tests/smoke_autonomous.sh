#!/usr/bin/env bash
# Smoke test of the autonomous governed pipeline (ctx.py v5.1).
#
# Builds a throw-away git repository (with a bare remote) in `mktemp -d`, puts fake
# `dotnet` and `gh` on PATH, and walks one feature (public_surface_delta: breaking) through
# the whole autonomous flow:
# feature-start -> macro panel (REVISE, business ESCALATE, answer, PASS) -> Gate 1 (an OPEN
# business decision first stops it, then L3 + breaking pass on their own) -> micro plan with
# three steps (1 and 2 in parallel, 3 depends on both) -> Gates 2/3 -> micro panel (a finding
# open three rounds -> ARBITRATE -> WAIVE MAJOR + ACCEPT BLOCKER -> extra round -> PASS) ->
# worktree steps -> verify-build -> code panel -> Gate 4 -> Gate 5 -> delivery -> render-log
# -> deliver (labelled maintainer-ack-required, not a draft: draftWhenAckRequired is false).
# It also checks these refusals: a scope violation in a step, `step-start` of a dependent
# step without `verify-build`, an APPROVE review report with an OPEN MAJOR finding, an
# ESCALATE without a `business:`/`constitutional:` category, `panel-start` while a business
# decision is pending, a WAIVE of a BLOCKER, and a macro-approver report without
# `## Business Decisions`.
#
# It never touches the repository it lives in: it only copies `.claude/orchestration/`
# (ctx.py, autonomy.json, the .md files) into the temporary repository.
#
# Usage: bash .claude/orchestration/scripts/tests/smoke_autonomous.sh
# Exit code 0 and a last line `SMOKE: PASS` mean every check held.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ORCH_SRC="$(cd "$HERE/../.." && pwd)"

TMP="$(cd "$(mktemp -d)" && pwd -P)"
trap 'rm -rf "$TMP"' EXIT

REPO="$TMP/repo"
REMOTE="$TMP/remote.git"
BIN="$TMP/bin"
WORK="$TMP/work"
mkdir -p "$REPO" "$BIN" "$WORK"

CHECKS=0
say()  { printf '\n== %s\n' "$*"; }
ok()   { CHECKS=$((CHECKS + 1)); printf '   ok: %s\n' "$*"; }
die()  { printf 'SMOKE: FAIL — %s\n' "$*" >&2; exit 1; }

# jget <key> : read JSON on stdin, print the value (lists space-separated)
jget() {
  python3 -c '
import json, sys
v = json.load(sys.stdin)[sys.argv[1]]
print(" ".join(str(x) for x in v) if isinstance(v, list) else v)' "$1"
}

# expect_fail <exit code> <pattern> <cmd...> : the command must fail that way
expect_fail() {
  local want=$1 pattern=$2 out code
  shift 2
  set +e
  out="$("$@" 2>&1)"
  code=$?
  set -e
  [ "$code" -eq "$want" ] || die "expected exit $want, got $code from: $* — $out"
  printf '%s' "$out" | grep -q -- "$pattern" || die "expected '$pattern' from: $* — $out"
  ok "refused as expected (exit $code): $pattern"
}

# ---------------------------------------------------------------- fake tools

cat > "$BIN/dotnet" <<'EOF'
#!/bin/sh
# Fake dotnet for the pipeline smoke test: always succeeds.
case "$1" in
  sln)
    echo "Project(s)"
    echo "----------"
    echo "Demo/Demo.csproj"
    ;;
  run)
    case "$*" in
      *Dsr.Ieg*)
        report=""
        while [ $# -gt 0 ]; do
          if [ "$1" = "--report" ]; then report="$2"; fi
          shift
        done
        [ -n "$report" ] && printf '{}\n' > "$report"
        ;;
      *Dsr.Qgs*)
        echo '{"outcome":"PASS","mode":"strict","reasons":["ok"],"counts":{},"regressions":{}}'
        ;;
    esac
    ;;
  *)
    echo "fake dotnet $*"
    ;;
esac
exit 0
EOF

cat > "$BIN/gh" <<'EOF'
#!/bin/sh
# Fake gh for the pipeline smoke test: records its arguments, prints a PR URL.
# `pr view` fails as real gh does when the branch has no PR yet.
echo "$*" >> "$(dirname "$0")/gh.log"
if [ "$1" = "pr" ] && [ "$2" = "view" ]; then
  echo "no pull requests found for branch \"$3\"" >&2
  exit 1
fi
if [ "$1" = "pr" ] && [ "$2" = "create" ]; then
  echo "https://github.com/example/smoke/pull/1"
fi
exit 0
EOF
chmod +x "$BIN/dotnet" "$BIN/gh"
export PATH="$BIN:$PATH"

# -------------------------------------------------------------- repositories

say "temporary repository with a bare remote"
git init -q --bare -b main "$REMOTE"
git init -q -b main "$REPO"
git -C "$REPO" config user.name "Pipeline Smoke"
git -C "$REPO" config user.email "smoke@example.invalid"
git -C "$REPO" config commit.gpgsign false

mkdir -p "$REPO/.claude/orchestration/scripts" "$REPO/src/Demo" "$REPO/.qgs" "$REPO/docs/Claude"
cp "$ORCH_SRC/scripts/ctx.py" "$REPO/.claude/orchestration/scripts/ctx.py"
cp "$ORCH_SRC/autonomy.json" "$ORCH_SRC"/*.md "$REPO/.claude/orchestration/"
printf '%s\n' '.claude/orchestration/context.json' '.claude/orchestration/runs/' \
  '.claude/orchestration/archive/' '/.worktrees/' > "$REPO/.gitignore"
printf 'Microsoft Visual Studio Solution File (fake)\n' > "$REPO/src/Dsr.Architecture.sln"
printf '<Project Sdk="Microsoft.NET.Sdk" />\n' > "$REPO/src/Demo/Demo.csproj"
printf 'namespace Demo;\n\ninternal static class Seed;\n' > "$REPO/src/Demo/Seed.cs"
printf '{}\n' > "$REPO/.qgs/baseline.json"
printf '# Multi-Agent Execution Log\n' > "$REPO/docs/Claude/MultiAgent-ExecutionLog.md"
git -C "$REPO" add -A
git -C "$REPO" commit -q -m "initial commit"
git -C "$REPO" remote add origin "$REMOTE"
git -C "$REPO" push -q -u origin main
ok "repository and remote created"

root_ctx() { python3 "$REPO/.claude/orchestration/scripts/ctx.py" "$@"; }
root_ctx status | grep -q 'feature-start' || die "status without context should point at feature-start"
ok "status without a context points at feature-start"

# ------------------------------------------------------------- feature-start

say "feature-start"
cat > "$WORK/spec.json" <<'EOF'
{
  "id": "FS-SMOKE-1",
  "title": "Smoke feature",
  "summary": "Three small internal types to exercise the autonomous flow.",
  "acceptance_criteria": ["types A, B and C exist", "C uses A and B"],
  "out_of_scope": [],
  "constraints": { "public_surface_delta": "breaking" },
  "references": []
}
EOF
root_ctx feature-start --spec "$WORK/spec.json" > "$WORK/feature-start.out"
WT="$REPO/.worktrees/fs-smoke-1"
[ -f "$WT/.claude/orchestration/context.json" ] || die "feature worktree has no context.json"
[ "$(git -C "$WT" rev-parse --abbrev-ref HEAD)" = "pipeline/fs-smoke-1" ] || die "wrong feature branch"
ok "worktree and branch pipeline/fs-smoke-1 created"

ctx() { python3 "$WT/.claude/orchestration/scripts/ctx.py" "$@"; }
ctx status | grep -q '^mode      : autonomous' || die "status must report mode: autonomous"
ctx validate | grep -q '^OK$' || die "validate after feature-start"
ok "status reports mode: autonomous; validate OK"

# ------------------------------------------------------------ review reports

# report <file> <reviewer> <phase> <subject> <verdict> [finding rows] [escalation]   (contracts §11)
report() {
  local file=$1 who=$2 phase=$3 subject=$4 verdict=$5 rows=${6:-} esc=${7:-None}
  {
    printf '## Reviewer\n%s\n\n## Phase\n%s\n\n## Subject\n%s\n\n## Verdict\n%s\n\n## Findings\n' \
      "$who" "$phase" "$subject" "$verdict"
    if [ -n "$rows" ]; then
      printf '| id | severity | status | where | finding | required_change | rule |\n'
      printf '|----|----------|--------|-------|---------|-----------------|------|\n'
      printf '%s\n' "$rows"
    else
      printf 'None\n'
    fi
    printf '\n## Escalation\n- %s\n' "$esc"
  } > "$file"
}

# approve_round <phase> : open a round, every listed reviewer approves, expect PASS
approve_round() {
  local phase=$1 out subject who file args=()
  out="$(ctx panel-start --phase "$phase")"
  subject="$(printf '%s' "$out" | jget subject)"
  for who in $(printf '%s' "$out" | jget reviewers); do
    file="$WORK/$phase-approve-$who.md"
    report "$file" "$who" "$phase" "$subject" APPROVE
    args+=(--report "$file")
  done
  ctx panel-record --phase "$phase" "${args[@]}" > /dev/null
  [ "$(ctx panel-close --phase "$phase" | jget outcome)" = "PASS" ] || die "$phase panel did not PASS"
  ok "$phase panel PASS on $subject"
}

# sa_round <phase> <tag> <verdict> <SA finding rows> : open a round where rev-software-architect
# reports the given rows and every other reviewer approves; print the panel-close JSON
sa_round() {
  local phase=$1 tag=$2 verdict=$3 rows=$4 out subject who file args=()
  out="$(ctx panel-start --phase "$phase")"
  subject="$(printf '%s' "$out" | jget subject)"
  for who in $(printf '%s' "$out" | jget reviewers); do
    file="$WORK/$phase-$tag-$who.md"
    if [ "$who" = "rev-software-architect" ]; then
      report "$file" "$who" "$phase" "$subject" "$verdict" "$rows"
    else
      report "$file" "$who" "$phase" "$subject" APPROVE
    fi
    args+=(--report "$file")
  done
  ctx panel-record --phase "$phase" "${args[@]}" > /dev/null
  ctx panel-close --phase "$phase"
}

# ------------------------------------------------------------------- macro

macro_plan() { # <file> <revision note>
  cat > "$1" <<EOF
# Macro Plan

## 1. Feature Decomposition
- Three internal types in the Demo project.

## 2. Modules Involved
- Demo

## 3. Data Flow
- C composes A and B.

## 4. Risks
### 4.1 Architecture Risks
- None.
### 4.2 Testing Risks
- None.
### 4.3 Governance Risks
- None.

## 5. Strategic Options
- One option.

## 6. Recommended Path
- The one option.

## Architecture
- Cardinal Rule Review: all PASS.

## Revision Log
- $2
EOF
}

say "macro plan and macro panel (REVISE, then PASS)"
macro_plan "$WORK/macro-v1.md" "R0 — initial"
ctx record-plan --kind macro --file "$WORK/macro-v1.md" > /dev/null

out="$(ctx panel-start --phase macro)"
subject="$(printf '%s' "$out" | jget subject)"
reviewers="$(printf '%s' "$out" | jget reviewers)"
case " $reviewers " in *" rev-software-architect "*) ;; *) die "rev-software-architect not on the panel";; esac
case " $reviewers " in *" rev-quality "*) ;; *) die "rev-quality not on the panel";; esac
[ "$subject" = "$(ctx hash "$WORK/macro-v1.md")" ] || die "macro panel subject is not the plan hash"

# Refusal 3: APPROVE with an OPEN MAJOR finding breaks contracts §11.
report "$WORK/bad-approve.md" rev-quality macro "$subject" APPROVE \
  '| QA-1 | MAJOR | OPEN | §4.2 Testing Risks | not honest | state the risks | tests/CLAUDE.md K.2 |'
expect_fail 2 "APPROVE with OPEN blocking findings" ctx panel-record --phase macro --report "$WORK/bad-approve.md"

args=()
for who in $reviewers; do
  file="$WORK/macro-r1-$who.md"
  if [ "$who" = "rev-software-architect" ]; then
    report "$file" "$who" macro "$subject" REVISE \
      '| SA-1 | MAJOR | OPEN | §5 Strategic Options | only one option | add a real alternative | CLAUDE.md §J Step 4 |'
  else
    report "$file" "$who" macro "$subject" APPROVE
  fi
  args+=(--report "$file")
done
ctx panel-record --phase macro "${args[@]}" > /dev/null
close="$(ctx panel-close --phase macro)"
[ "$(printf '%s' "$close" | jget outcome)" = "REVISE" ] || die "macro round 1 should be REVISE"
[ "$(printf '%s' "$close" | jget synthesisRequired)" = "False" ] || die "one revising reviewer needs no synthesis"
ok "macro round 1: REVISE (SA-1 open)"

printf '## Business Decisions\nNone\n' > "$WORK/approver-early.md"
expect_fail 2 "macro review panel has not passed" \
  ctx approve-macro --panel --report "$WORK/approver-early.md" --spec "$WORK/spec.json"

macro_plan "$WORK/macro-v2.md" "R1 — SA-1: added the alternative"
ctx record-plan --kind macro --file "$WORK/macro-v2.md" > /dev/null
MACRO_HASH="$(ctx hash "$WORK/macro-v2.md")"

say "macro round 2: a business escalation stops the run until the maintainer answers"
out="$(ctx panel-start --phase macro)"
[ "$(printf '%s' "$out" | jget round)" = "2" ] || die "expected macro round 2"
R2_REVIEWERS="$(printf '%s' "$out" | jget reviewers)"

# Case a: ESCALATE without a business:/constitutional: category is a contract violation.
report "$WORK/bad-escalate.md" rev-quality macro "$MACRO_HASH" ESCALATE "" "the team should talk about retries"
expect_fail 2 "ContractViolation: rev-quality returned ESCALATE without" \
  ctx panel-record --phase macro --report "$WORK/bad-escalate.md"

# Case b: a business: escalation creates BD-1 and closes the round with exit 4.
args=()
for who in $R2_REVIEWERS; do
  file="$WORK/macro-r2-$who.md"
  case "$who" in
    rev-software-architect)
      report "$file" "$who" macro "$MACRO_HASH" APPROVE \
        '| SA-1 | MAJOR | RESOLVED | §5 Strategic Options | only one option | add a real alternative | CLAUDE.md §J Step 4 |' ;;
    rev-quality)
      report "$file" "$who" macro "$MACRO_HASH" ESCALATE "" \
        "business: when C cannot combine A and B, should it reject the request or fall back to A alone?" ;;
    *)
      report "$file" "$who" macro "$MACRO_HASH" APPROVE ;;
  esac
  args+=(--report "$file")
done
ctx panel-record --phase macro "${args[@]}" > /dev/null
set +e
close="$(ctx panel-close --phase macro 2> /dev/null)"
code=$?
set -e
[ "$code" -eq 4 ] || die "panel-close with a business escalation must exit 4, got $code"
[ "$(printf '%s' "$close" | jget outcome)" = "ESCALATE" ] || die "macro round 2 should ESCALATE"
[ "$(printf '%s' "$close" | jget businessDecisions)" = "BD-1" ] || die "the business escalation should create BD-1"
ok "business escalation: panel-close exit 4, BD-1 pending"
ctx status | grep -q '^decisions : 0 decided, 1 pending — BD-1' || die "status must list BD-1 as pending"
ok "status lists BD-1 as pending"

expect_fail 4 "waits for the user's business decisions: BD-1" ctx panel-start --phase macro

resume="$(ctx decision-record --id BD-1 --answer "Reject the request; never fall back silently.")"
[ "$(printf '%s' "$resume" | jget panelsResumed)" = "macro" ] || die "decision-record must reopen the macro panel"
[ -z "$(printf '%s' "$resume" | jget pending)" ] || die "no decision should stay pending"
grep -q 'answer (user): Reject the request; never fall back silently.' "$WT"/.claude/orchestration/runs/*/decisions.md \
  || die "the ledger must hold the user's answer verbatim"
ok "decision-record BD-1 reopened the macro panel; ledger holds the answer"

out="$(ctx panel-start --phase macro)"
[ "$(printf '%s' "$out" | jget round)" = "3" ] || die "expected macro round 3 after the answer"
[ "$(printf '%s' "$out" | jget roundLimit)" = "5" ] || die "the reopened panel gets a fresh round budget"
args=()
for who in $(printf '%s' "$out" | jget reviewers); do
  file="$WORK/macro-r3-$who.md"
  report "$file" "$who" macro "$MACRO_HASH" APPROVE
  args+=(--report "$file")
done
ctx panel-record --phase macro "${args[@]}" > /dev/null
[ "$(ctx panel-close --phase macro | jget outcome)" = "PASS" ] || die "macro round 3 should PASS"
ok "macro round 3: PASS"

say "Gate 1 (approve-macro --panel): business decisions first, then L3 + breaking on their own"
approver() { # <file> <business decisions body>
  cat > "$1" <<EOF
## Plan Hash
$MACRO_HASH

## Verdict
APPROVE

## Change Level
L3 — breaking change to a public member (CLAUDE.md §B)

## Maintainer Ack
REQUIRED — L3 and public_surface_delta breaking (macro-approver, Maintainer Ack)

$2

## Cardinal Rule Review
- C.1: PASS — no new edges
- C.2: PASS — no provider concepts
- C.3: PASS — break declared, ApiCompat-classified
- C.4: PASS — no persistence abstraction
- C.5: PASS — no deprecation

## Checklist
| check | result | evidence |
|-------|--------|----------|
| 1 | PASS | §1 |

## Required Revisions
- None

## Escalation Reason
- None
EOF
}

approver "$WORK/approver-nobd.md" ""
expect_fail 2 "lacks \`## Business Decisions\`" \
  ctx approve-macro --panel --report "$WORK/approver-nobd.md" --spec "$WORK/spec.json"

# Case d: an OPEN row stops Gate 1 with exit 4 until the maintainer answers.
approver "$WORK/approver.md" "## Business Decisions
| decision | settled_by | options | recommended |
|----------|------------|---------|-------------|
| C rejects a request when A and B disagree | BD-1 | - | - |
| Should B's renamed member keep the old name for one release? | OPEN | A) rename now ; B) keep both | A |"
expect_fail 4 "Gate 1 waits for the user's business decisions: BD-2" \
  ctx approve-macro --panel --report "$WORK/approver.md" --spec "$WORK/spec.json"
ctx status | grep -q '^stage     : macro_refinement' || die "Gate 1 must not pass while BD-2 is pending"
ctx decision-record --id BD-2 --answer "A: rename now, the 2.0 release notes list it." > /dev/null
ok "BD-2 recorded"

ctx approve-macro --panel --report "$WORK/approver.md" --spec "$WORK/spec.json" | grep -q 'Gate 1 PASS' \
  || die "Gate 1 did not pass"
gate1="$(python3 -c 'import json,sys; g=json.load(open(sys.argv[1]))["gates"]["1"]; print(g["changeLevel"], g["approvedBy"])' \
  "$WT/.claude/orchestration/context.json")"
[ "$gate1" = "L3 agent:macro-approver+panel" ] || die "Gate 1 should be L3 by the panel, got: $gate1"
ctx status | grep '^ack       : maintainer ack required' | grep -q 'L3 and public_surface_delta breaking' \
  || die "the macro-approver ack must be recorded as a PR label reason, not a stop"
ok "Gate 1 PASS on its own with L3 and public_surface_delta: breaking (ack recorded for the PR)"

# ------------------------------------------------------------------- micro

say "micro plan (3 steps: 1 and 2 in parallel, 3 depends on 1, 2), Gates 2/3, micro panel"
cat > "$WORK/micro-v1.md" <<'EOF'
# Micro Plan

## Files
| file_path | responsibility | change_type | test_file | test_strategy | expected_ieg_tier | risk | cardinal_touch |
|-----------|----------------|-------------|-----------|---------------|-------------------|------|----------------|
| `src/Demo/A.cs` | Type A | new | `tests/Demo.Tests/ATests.cs` | Unit — pure logic | HIGH — direct | None | None |
| `src/Demo/B.cs` | Type B | new | `tests/Demo.Tests/BTests.cs` | Unit — pure logic | HIGH — direct | None | None |
| `src/Demo/C.cs` | Type C composes A and B | new | `tests/Demo.Tests/CTests.cs` | Unit — pure logic | HIGH — direct | None | None |

## Execution Steps
| step | file_paths | depends_on |
|------|------------|------------|
| 1 | `src/Demo/A.cs`, `tests/Demo.Tests/ATests.cs` | — |
| 2 | `src/Demo/B.cs`, `tests/Demo.Tests/BTests.cs` | — |
| 3 | `src/Demo/C.cs`, `tests/Demo.Tests/CTests.cs` | 1, 2 |

## Stage Gate Pre-Check
- Gate 2: PASS
- Gate 3: PASS
EOF
ctx record-plan --kind micro --file "$WORK/micro-v1.md" > /dev/null
expect_fail 2 "Gates 2 and 3" ctx panel-start --phase micro
ctx gate --n 2 --result PASS --reason "schema complete" > /dev/null
ctx gate --n 3 --result PASS --reason "no unjustified LOW/NONE tiers" > /dev/null
expect_fail 2 "micro review panel has not passed" ctx advance --to implementation

say "micro panel: a finding open three rounds is arbitrated"
SA_OPEN='| SA-1 | BLOCKER | OPEN | step 3 | C has no failure path | add the rejection path (BD-1) | CLAUDE.md §D |
| SA-2 | MAJOR | OPEN | step 1 | A is not sealed | seal A | CLAUDE.md §G |'
micro_rev() { # <version>
  { cat "$WORK/micro-v1.md"; printf '\n## Revision Log\n- R%s\n' "$1"; } > "$WORK/micro-v$1.md"
  ctx record-plan --kind micro --file "$WORK/micro-v$1.md" > /dev/null
  ctx gate --n 2 --result PASS --reason "schema complete" > /dev/null
  ctx gate --n 3 --result PASS --reason "no unjustified LOW/NONE tiers" > /dev/null
}
for r in 1 2 3; do
  [ "$r" -gt 1 ] && micro_rev "$r"
  outcome="$(sa_round micro "r$r" REVISE "$SA_OPEN" | jget outcome)"
  if [ "$r" -lt 3 ]; then
    [ "$outcome" = "REVISE" ] || die "micro round $r should be REVISE, got $outcome"
  else
    [ "$outcome" = "ARBITRATE" ] || die "micro round 3 should be ARBITRATE, got $outcome"
  fi
done
ok "SA-1/SA-2 open three rounds in a row: ARBITRATE"
expect_fail 2 "waits for arbitration" ctx panel-start --phase micro

# Case c: a BLOCKER can never be waived.
cat > "$WORK/arb-bad.md" <<'EOF'
## Rulings
| finding_id | ruling | reason |
|------------|--------|--------|
| SA-1 | WAIVE | the failure path can wait |
| SA-2 | WAIVE | sealing is cosmetic here (CLAUDE.md §D, ergonomics) |
EOF
expect_fail 2 "SA-1 is a BLOCKER; a BLOCKER cannot be waived" ctx panel-arbitrate --phase micro --file "$WORK/arb-bad.md"

cat > "$WORK/arb.md" <<'EOF'
## Rulings
| finding_id | ruling | reason |
|------------|--------|--------|
| SA-1 | ACCEPT | correctness first (CLAUDE.md §D 1): add the rejection path BD-1 decided |
| SA-2 | WAIVE | sealing is cosmetic here (CLAUDE.md §D, ergonomics) |
EOF
arb="$(ctx panel-arbitrate --phase micro --file "$WORK/arb.md")"
[ "$(printf '%s' "$arb" | jget outcome)" = "REVISE" ] || die "WAIVE + ACCEPT should give REVISE"
[ "$(printf '%s' "$arb" | jget waived)" = "SA-2" ] || die "SA-2 should be waived"
[ "$(printf '%s' "$arb" | jget accepted)" = "SA-1" ] || die "SA-1 should be accepted"
ok "arbitration: ACCEPT SA-1 + WAIVE SA-2 -> REVISE"

micro_rev 4
out="$(sa_round micro r4 REVISE '| SA-1 | BLOCKER | RESOLVED | step 3 | C has no failure path | add the rejection path (BD-1) | CLAUDE.md §D |
| SA-2 | MAJOR | OPEN | step 1 | A is not sealed | seal A | CLAUDE.md §G |')"
[ "$(printf '%s' "$out" | jget round)" = "4" ] || die "the arbitrated panel should get a fourth round"
[ "$(printf '%s' "$out" | jget outcome)" = "PASS" ] || die "micro round 4 should PASS (SA-1 resolved, SA-2 waived)"
printf '%s' "$out" | python3 -c 'import json,sys; a=json.load(sys.stdin)["advisory"]; assert [x["id"] for x in a if x["waived"]]==["SA-2"]' \
  || die "the waived SA-2 must stay listed as advisory"
ok "extra round 4: PASS, waived SA-2 still listed"
ctx advance --to implementation > /dev/null
ok "stage implementation"

# ----------------------------------------------------------- implementation

say "wave 1: steps 1 and 2 in parallel worktrees"
waves="$(ctx waves)"
[ "$(printf '%s' "$waves" | jget ready)" = "1 2" ] || die "ready steps should be 1 2"
[ "$(printf '%s' "$waves" | python3 -c 'import json,sys; print(json.load(sys.stdin)["waves"])')" = "[[1, 2], [3]]" ] \
  || die "waves should be [[1, 2], [3]]"
ok "waves: [[1, 2], [3]]"

expect_fail 2 "depends on unfinished steps" ctx step-start --n 3

S1="$(ctx step-start --n 1 | jget worktree)"
S2="$(ctx step-start --n 2 | jget worktree)"
[ -d "$S1" ] && [ -d "$S2" ] && [ "$S1" != "$S2" ] || die "step worktrees not created"
ok "two step worktrees open at the same time"

write_step() { # <worktree> <letter>
  mkdir -p "$1/src/Demo" "$1/tests/Demo.Tests"
  printf 'namespace Demo;\n\ninternal sealed class %s;\n' "$2" > "$1/src/Demo/$2.cs"
  printf 'namespace Demo.Tests;\n\npublic sealed class %sTests;\n' "$2" > "$1/tests/Demo.Tests/$2Tests.cs"
}
write_step "$S1" A
write_step "$S2" B

# Refusal 1: a file outside the step is a scope violation; the worktree is kept.
printf 'namespace Demo;\n\ninternal sealed class Stray;\n' > "$S1/src/Demo/Stray.cs"
expect_fail 2 "SCOPE VIOLATION in step 1" ctx step --n 1
[ -d "$S1" ] || die "the step worktree must be kept after a scope violation"
rm "$S1/src/Demo/Stray.cs"

ctx step --n 1 | grep -q 'completed and merged' || die "step 1 did not merge"
ctx step --n 2 | grep -q 'completed and merged' || die "step 2 did not merge"
[ -f "$WT/src/Demo/A.cs" ] && [ -f "$WT/src/Demo/B.cs" ] || die "merged files missing on the feature branch"
[ ! -e "$S1" ] && [ ! -e "$S2" ] || die "step worktrees must be removed after the merge"
ok "steps 1 and 2 merged; worktrees removed"

say "wave 2: step 3 needs verify-build first"
# Refusal 2: a dependent step cannot start on an unverified HEAD.
expect_fail 2 "verify-build" ctx step-start --n 3
ctx verify-build 2> /dev/null | grep -q 'BUILD: OK' || die "verify-build failed"
S3="$(ctx step-start --n 3 | jget worktree)"
[ -f "$S3/src/Demo/A.cs" ] && [ -f "$S3/src/Demo/B.cs" ] || die "step 3 worktree lacks the merged steps"
write_step "$S3" C
ctx step --n 3 | grep -q 'completed and merged' || die "step 3 did not merge"
ok "step 3 merged"

expect_fail 2 "verify-build" ctx advance --to governance
ctx verify-build 2> /dev/null | grep -q 'BUILD: OK' || die "verify-build failed"
ctx advance --to governance > /dev/null
ok "stage governance"

# --------------------------------------------------------------- governance

say "code panel, Gate 4, Gate 5"
cat > "$WORK/audit.md" <<'EOF'
## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| over-engineering-guard | APPROVE | CLAUDE.md §E.2 |

## Conflicts
- None

## Tier Mapping
- T0: []
- T1: []
- T2: []

## Final Decision
APPROVE

## Required Actions
None
EOF
expect_fail 2 "code review panel has not passed" ctx gate --n 4 --result PASS --report "$WORK/audit.md"
approve_round code
ctx gate --n 4 --result PASS --report "$WORK/audit.md" | grep -q 'Gate 4: PASS' || die "Gate 4 did not pass"
ok "Gate 4 PASS"
expect_fail 2 "Gate 5" ctx advance --to delivery
ctx qgs-gate 2> /dev/null | grep -q 'Gate 5: PASS — READY' || die "Gate 5 did not pass"
ls "$WT"/.claude/orchestration/runs/*/gate-5-run-*/gate.json > /dev/null || die "gate.json not stored"
ok "Gate 5 PASS (READY), gate.json stored"

# ----------------------------------------------------------------- delivery

say "delivery: render-log and deliver"
ctx advance --to delivery > /dev/null
ctx render-log > /dev/null
grep -q 'Gate 5: PASS' "$WT/docs/Claude/MultiAgent-ExecutionLog.md" || die "render-log did not write the run"
cat > "$WORK/pr.md" <<'EOF'
# chore(demo): smoke feature

## Summary
Three internal types.
EOF
deliver_out="$(ctx deliver --body "$WORK/pr.md" 2> /dev/null)"
printf '%s' "$deliver_out" | grep -q 'Gate 6: PASS — PR https://github.com/example/smoke/pull/1' \
  || die "deliver did not record the PR: $deliver_out"
git -C "$REMOTE" rev-parse --verify --quiet refs/heads/pipeline/fs-smoke-1 > /dev/null \
  || die "feature branch not pushed to the remote"
[ "$(git -C "$REMOTE" rev-parse refs/heads/pipeline/fs-smoke-1)" = "$(git -C "$WT" rev-parse HEAD)" ] \
  || die "remote branch is not the delivered HEAD"
grep -q -- 'pr create --base main --head pipeline/fs-smoke-1 --title chore(demo): smoke feature' "$BIN/gh.log" \
  || die "gh pr create was not called as expected"
grep -q -- '--draft' "$BIN/gh.log" && die "draftWhenAckRequired is false: the PR must not be a draft"
grep -q -- '--label maintainer-ack-required' "$BIN/gh.log" || die "the ack label (delivery.ackLabel) is missing"
grep -q -- '--label pipeline' "$BIN/gh.log" || die "the pipeline label is missing"
[ "$(git -C "$REMOTE" rev-parse refs/heads/main)" = "$(git -C "$REPO" rev-parse main)" ] \
  || die "the base branch moved: deliver must never merge"
ok "branch pushed, PR opened (not draft, labelled maintainer-ack-required), base branch untouched"

ctx status | grep -q '^stage     : done' || die "final stage is not done"
ctx status | grep -q 'G6=PASS' || die "Gate 6 not recorded"
ctx validate | grep -q '^OK$' || die "final validate reported problems"
ok "stage done, Gates 1-6 PASS, validate OK"

printf '\nSMOKE: PASS (%d checks)\n' "$CHECKS"
