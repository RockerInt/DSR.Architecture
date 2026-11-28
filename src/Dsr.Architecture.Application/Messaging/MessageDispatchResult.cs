namespace Dsr.Architecture.Application.Messaging;

public sealed record MessageDispatchResult(
    bool       Success,
    bool       Retry,
    TimeSpan?  RetryDelay,
    string?    Reason,
    Exception? Exception = null)
{
    public static MessageDispatchResult Ok()
        => new(true,  false, null, null);

    public static MessageDispatchResult RetryLater(TimeSpan delay, string reason, Exception? ex = null)
        => new(false, true,  delay, reason, ex);

    public static MessageDispatchResult DeadLetter(string reason, Exception? ex = null)
        => new(false, false, null,  reason, ex);
}
