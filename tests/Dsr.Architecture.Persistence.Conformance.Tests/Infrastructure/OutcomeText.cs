using Dsr.Architecture.Result;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

internal static class OutcomeText
{
    public static string Describe<T>(Outcome<T> o)
        => o.IsSuccess ? "Success" : "Failure[" + string.Join("; ", (o.Errors ?? []).Select(e => $"{e.Code}/{e.Category}: {e.Message} ({e.Cause?.GetType().Name}: {e.Cause?.Message})")) + "]" + (o.Errors is null ? " (Errors == null)" : "");

    public static string Describe(Outcome o)
        => o.IsSuccess ? "Success" : "Failure[" + string.Join("; ", (o.Errors ?? []).Select(e => $"{e.Code}/{e.Category}: {e.Message} ({e.Cause?.GetType().Name}: {e.Cause?.Message})")) + "]" + (o.Errors is null ? " (Errors == null)" : "");
}
