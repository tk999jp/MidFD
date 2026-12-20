namespace MidFD.Services.Workspace;

public enum WorkspaceStateLoadStatus
{
    Loaded,
    NotFound,
    Failed
}

public readonly record struct WorkspaceStateLoadResult(
    WorkspaceStateLoadStatus Status,
    WorkspaceState? State = null,
    Exception? Error = null,
    string? FailureReason = null)
{
    public static WorkspaceStateLoadResult Loaded(WorkspaceState state)
        => new(WorkspaceStateLoadStatus.Loaded, state);

    public static WorkspaceStateLoadResult NotFound()
        => new(WorkspaceStateLoadStatus.NotFound);

    public static WorkspaceStateLoadResult Failed(Exception? error = null, string? reason = null)
        => new(WorkspaceStateLoadStatus.Failed, null, error, reason ?? error?.Message);
}

public interface IWorkspaceStateStore
{
    WorkspaceState? Load();

    WorkspaceStateLoadResult LoadWithStatus()
    {
        WorkspaceState? state = Load();
        return state?.RestoreSnapshot?.Categories is { Count: > 0 }
            ? WorkspaceStateLoadResult.Loaded(state)
            : WorkspaceStateLoadResult.NotFound();
    }

    void Save(WorkspaceState state);

    void Clear();
}
