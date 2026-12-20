namespace MidFD.Models;

public enum FileOperationItemProgressKind
{
    Copy,
    Move,
    Delete,
    Restore,
    Other,
    Pack
}

public sealed record FileOperationItemProgressState(
    FileOperationItemProgressKind OperationKind,
    int CurrentItems,
    int TotalItems,
    bool IsIndeterminate,
    bool IsActive,
    string CurrentFileName = "",
    string? OperationDisplayName = null)
{
    public PackProgress? PackProgress { get; init; }
}
