using System.Text.Json.Serialization;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

/// <summary>
/// Source-generated JSON serialization context for <see cref="EnvelopeHeaders"/>.
/// Provides the <b>canonical</b> allocation-controlled serializer path used by
/// every outbox implementation. A well-formed <see cref="EnvelopeHeaders"/>
/// graph MUST NOT produce a <see cref="System.Text.Json.JsonException"/>
/// through this context; any failure therefore indicates a programmer error
/// (a non-serializable extension value) or a corrupted persisted row — both
/// of which are non-recoverable runtime conditions and MUST surface as
/// thrown exceptions, never as silently swallowed <c>Result.Invalid</c>.
/// </summary>
/// <remarks>
/// Options mirror <see cref="System.Text.Json.JsonSerializerDefaults.Web"/>
/// (camelCase property naming, case-insensitive read, number-from-string
/// read) so that rows serialized by earlier reflection-based paths continue
/// to deserialize identically through this context.
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(EnvelopeHeaders))]
public sealed partial class EnvelopeHeadersJsonContext : JsonSerializerContext;
