namespace Dsr.Ieg.Model;

public enum MappingFailureKind { NO_TEST_PROJECT, NO_MAPPING_FOUND, AMBIGUOUS_MAPPING }

public sealed record MappingFailure(string SourceFile, MappingFailureKind Kind, string Detail);
