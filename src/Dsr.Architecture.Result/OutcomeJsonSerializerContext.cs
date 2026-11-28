using System.Text.Json.Serialization;
using Dsr.Architecture.Result.Paging;

namespace Dsr.Architecture.Result;

/// <summary>
/// Source-generated JSON context for every V2 outcome shape. Drives
/// byte-exact round-trip round-trips asserted in conformance tests.
/// Adding a new <see cref="Outcome{T}"/> close ups via
/// <see cref="JsonSerializableAttribute"/> declarations below.
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = false,
    GenerationMode = JsonSourceGenerationMode.Default,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    PropertyNamingPolicy = JsonKnownNamingPolicy.Unspecified)]
[JsonSerializable(typeof(Outcome))]
[JsonSerializable(typeof(Outcome<string>))]
[JsonSerializable(typeof(Outcome<int>))]
[JsonSerializable(typeof(Outcome<long>))]
[JsonSerializable(typeof(Outcome<Guid>))]
[JsonSerializable(typeof(Outcome<bool>))]
[JsonSerializable(typeof(Error))]
[JsonSerializable(typeof(ErrorCode))]
[JsonSerializable(typeof(ErrorCategory))]
[JsonSerializable(typeof(IReadOnlyList<Error>))]
[JsonSerializable(typeof(PageInfo))]
[JsonSerializable(typeof(PagedOutcome<string>))]
[JsonSerializable(typeof(PagedOutcome<int>))]
[JsonSerializable(typeof(PagedOutcome<Guid>))]
public partial class OutcomeJsonSerializerContext : JsonSerializerContext
{
}
