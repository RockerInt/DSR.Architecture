# ADR-REL-003: Kafka offset commit policy, consume-loop failure visibility, keyless partitioning

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-025, REL-026, REL-032, REL-033, REL-034
- **Affected packages:** Infrastructure.EDA.Providers.Kafka
- **Public-API impact:** Additive options (retry cap, DLQ-failure behavior). The partitioning behavior changes (keyless messages are now spread): semantic change, documented.
- **ApiCompat classification:** Additive (members). Behavior change for keyless messages: release notes.
- **Must land before 2.0:** Yes (unpublished package; defaults must be right before first release).

## Context and evidence
- **REL-025 (EXECUTED):** `KafkaMessageMapper.cs:260-268` throws on every framework message. The loop is an unobserved `Task.Run`
  (`KafkaConsumerHost.cs:106`), so the host stays up, logs nothing, and `StopAsync` throws.
- **REL-026 (EXECUTED):** a null key is coerced to an empty key (`KafkaMessageMapper.cs:33`), so all 1,000 keyless events landed in one partition.
- **REL-032 (STATIC):** after a DLQ failure there is no `Seek`, and later offsets are committed past the failed message.
- **REL-033 (STATIC):** retries are unbounded.

## Decisions proposed
1. **Commit policy.** An offset is stored only after its disposition completes: handled, dead-lettered, or explicitly skipped by
   policy. If the DLQ write fails, the consumer **seeks back to the failed offset and pauses the partition** with backoff. It never
   stores a later offset for that partition. The offset is retained for operator intervention only together with a health signal.
2. **Retry cap.** `MaxDeliveryAttempts` (default 5) applies to the Retry disposition, tracked per message in a header or in
   memory. Once exhausted, the disposition is DeadLetter.
3. **Loop failure visibility.**
   - The consume loop is a supervised `BackgroundService`. Its fault is logged at Critical, recorded in a metric
     (`dsr.eda.consumer.faulted`), and reported through an `IHealthCheck` (Unhealthy).
   - The loop restarts with backoff, or stops the host (`StopApplication`) according to the option `OnLoopFault = Restart | StopHost`
     (default: Restart).
   - `StopAsync` never rethrows a loop fault that was already reported.
4. **Keyless partitioning.** A null key stays null, so librdkafka's random or sticky partitioner applies. This is the documented
   intent at `KafkaPartitionStrategy.cs:12`.

## Options considered
- Auto-commit: rejected, because offsets advance before processing.
- Synchronous per-message commit by default: rejected for throughput. It remains available (`CommitMode.PerMessage`).

## Consequences
The provider gets its first test project (it absorbs the Kafka part of FS-QGS-B). The conformance suite covers the round-trip,
the DLQ-down case, rebalance, loop death and partition spread.
