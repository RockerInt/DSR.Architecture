#!/bin/zsh
# Usage: run-experiment.sh E1   (repeatable; see 05-AI-Friendliness.md for Codex/Gemini variants)
E=$1; C=../dsr-deep-review-scratch/consumer
cd $C/$E || exit 1
claude -p "$(cat PROMPT.md)" --model claude-opus-5-5 --strict-mcp-config \
  --allowedTools "Bash" "Read" "Write" "Edit" "Glob" "Grep" \
  --disallowedTools "WebSearch" "WebFetch" "Agent" \
  --max-budget-usd 40 --output-format stream-json --verbose > logs/transcript.jsonl 2> logs/stderr.txt
echo "EXIT=$?" > logs/exit.txt
