namespace Dsr.Ieg.Model;

public sealed class ChangeSet
{
    public required IReadOnlyList<string> AddedOrModified { get; init; }
    public required IReadOnlyList<string> Deleted { get; init; }
}
