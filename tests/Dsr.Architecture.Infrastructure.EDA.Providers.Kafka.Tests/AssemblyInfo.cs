// K.2.3 justification: the Kafka repros share one Kafka broker and one PostgreSQL container, and the static Probe state
// (OrderPlaced handling is recorded per topic in a process-wide dictionary). Recorded in ResidualRisks.md.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
