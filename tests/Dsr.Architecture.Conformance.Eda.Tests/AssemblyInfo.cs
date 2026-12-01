// Timing-sensitive repros (outbox retry spacing, dispatcher races) must not compete for CPU with other classes.
// K.2.3 justification: the quarantined repros share the remaining static state (Probe, RecordingInboxStore; RecordingPublisher is per-test instance state) and
// three Testcontainers (PostgreSQL, SQL Server, NATS) under load. Recorded in ResidualRisks.md.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
