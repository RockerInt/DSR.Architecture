namespace Dsr.Architecture.Application.UseCases;

public interface IIdempotentCommand
{
    string    IdempotencyKey { get; }
    TimeSpan? IdempotencyTtl => null;
}
