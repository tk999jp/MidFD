using MidFD.Models;
using MidFD.Services;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;

namespace MidFD.Runtime;

internal enum TransferQueueTaskStatus
{
    Registered,
    Queued,
    Running,
    Stopped,
    Succeeded,
    Partial,
    Failed,
    Canceled,
    Skipped
}

internal enum TransferQueueTaskOrigin
{
    Other,
    OrdinaryCopyMove,
    ManagerRegistration
}

internal enum TransferQueueStopReason
{
    None,
    ExplicitUser,
    PriorityInterrupt,
    AwaitingDecision
}

internal enum TransferQueueActionRejectionReason
{
    None,
    QueueShuttingDown,
    InvalidSelection,
    DraftNotFound,
    DraftAlreadyPromoted,
    DraftGenerationChanged,
    TaskNotFound,
    AttemptChanged,
    TaskNotStopped,
    MoveCleanupPending,
    MoveCheckpointMayContainCommittedMutation,
    CopyCheckpointUncertain
}

internal enum TransferQueueDraftStage
{
    Editing,
    Held
}

internal enum TransferQueueProgressPhase
{
    Registered,
    Queued,
    Preparing,
    Copying,
    Verifying,
    Finalizing,
    FinalizingMove,
    Canceling,
    Stopped,
    Completed,
    Canceled,
    Unknown
}

internal readonly record struct TransferPlanAction(
    string SourcePath,
    string DestinationPath,
    bool Skip,
    bool Overwrite,
    bool IsDirectory,
    bool IsDirectoryMergeRoot,
    TransferPathSnapshot SourceSnapshot,
    TransferPathSnapshot DestinationSnapshot,
    IReadOnlyList<TransferSourceDirectoryIdentity>? MergeSourceDirectories = null,
    bool MergeSourceDirectoryCaptureComplete = true);

internal readonly record struct TransferPathSnapshot(
    bool Exists,
    bool IsDirectory,
    bool IsReparsePoint,
    long Length,
    long LastWriteUtcTicks)
{
    public static TransferPathSnapshot Capture(string path)
    {
        if (!ReparsePointHelper.Exists(path))
        {
            return new TransferPathSnapshot(false, false, false, 0, 0);
        }

        bool isReparsePoint = ReparsePointHelper.IsReparsePoint(path);
        bool isDirectory = ReparsePointHelper.IsDirectory(path);
        if (isDirectory)
        {
            var info = new DirectoryInfo(path);
            return new TransferPathSnapshot(
                true,
                true,
                isReparsePoint,
                0,
                info.LastWriteTimeUtc.Ticks);
        }

        var file = new FileInfo(path);
        return new TransferPathSnapshot(
            true,
            false,
            isReparsePoint,
            file.Length,
            file.LastWriteTimeUtc.Ticks);
    }
}

internal readonly record struct TransferFileSnapshot(
    long Length,
    long CreationUtcTicks,
    long LastWriteUtcTicks,
    FileAttributes Attributes,
    uint VolumeSerialNumber = 0,
    ulong FileIndex = 0);

internal sealed record TransferFileStreamsSnapshot(
    bool EnumerationSupported,
    IReadOnlyDictionary<string, long> AlternateStreams);

internal sealed record TransferPreparedLinkSnapshot(
    TransferFileSnapshot FileSnapshot,
    uint ReparseTag,
    bool IsDirectory,
    string LinkTarget);

internal sealed record PreparedDirectoryMoveEvidence(
    string SourceRoot,
    string DestinationRoot,
    IReadOnlyDictionary<string, long> ExpectedManifest,
    IReadOnlyDictionary<string, TransferFileSnapshot> ExpectedSourceSnapshots,
    IReadOnlyDictionary<string, TransferFileStreamsSnapshot> ExpectedSourceStreams,
    IReadOnlyDictionary<string, TransferPreparedLinkSnapshot> ExpectedSourceLinks);

internal sealed record PreparedDirectoryMoveDestinationEvidence(
    string DestinationRoot,
    IReadOnlyDictionary<string, long> ExpectedManifest,
    IReadOnlyDictionary<string, TransferFileSnapshot> ExpectedSnapshots,
    IReadOnlyDictionary<string, TransferFileStreamsSnapshot> ExpectedStreams,
    IReadOnlyDictionary<string, TransferPreparedLinkSnapshot> ExpectedLinks);

internal enum TransferItemExecutionState
{
    NotCompleted,
    DestinationCommitted,
    Completed,
    Skipped,
    Uncertain
}

internal sealed record TransferActionItemCheckpoint(
    string SourcePath,
    string DestinationPath,
    bool IsDirectory,
    bool IsReparsePoint,
    bool WasOverwritten,
    TransferItemExecutionState State,
    TransferFileSnapshot? SourceIdentity = null,
    TransferFileSnapshot? DestinationIdentity = null,
    TransferFileStreamsSnapshot? SourceStreams = null,
    TransferFileStreamsSnapshot? DestinationStreams = null,
    bool CreatedDestinationDirectory = false,
    bool RemovedSourceDirectory = false,
    long TransferredBytes = 0,
    FileOperationTransferUndoEvidence? DestinationEvidence = null,
    FileOperationTransferUndoEvidence? SourceEvidence = null,
    string? FailureMessage = null,
    string? DestinationEvidenceCaptureError = null,
    string? SourceEvidenceCaptureError = null,
    bool DestinationEvidenceCaptureAttempted = false,
    bool SourceEvidenceCaptureAttempted = false,
    uint? SourceLinkReparseTag = null,
    string? SourceLinkTarget = null,
    uint? DestinationLinkReparseTag = null,
    string? DestinationLinkTarget = null);

internal sealed record TransferMoveCheckpoint(
    string SourcePath,
    string DestinationPath,
    bool IsDirectory,
    IReadOnlyDictionary<string, TransferActionItemCheckpoint>? ItemCheckpoints = null);

internal sealed record TransferMoveFinalizationEvidence(
    Guid TaskId,
    int ActionIndex,
    int FinalizedAttempt,
    TransferMoveCheckpoint Checkpoint);

internal static class TransferCheckpointSnapshot
{
    public static bool IsFrozen(TransferMoveCheckpoint checkpoint)
        => checkpoint.ItemCheckpoints is ImmutableDictionary<string, TransferActionItemCheckpoint>;

    public static TransferMoveCheckpoint Freeze(TransferMoveCheckpoint checkpoint)
        => checkpoint with
        {
            ItemCheckpoints = checkpoint.ItemCheckpoints is null
                ? null
                : FreezeItems(checkpoint.ItemCheckpoints)
        };

    public static ImmutableDictionary<string, TransferActionItemCheckpoint> FreezeItems(
        IReadOnlyDictionary<string, TransferActionItemCheckpoint>? items)
    {
        if (items is null || items.Count == 0)
        {
            return ImmutableDictionary.Create<string, TransferActionItemCheckpoint>(StringComparer.OrdinalIgnoreCase);
        }
        return items.ToImmutableDictionary(
            pair => pair.Key,
            pair => FreezeItem(pair.Value),
            StringComparer.OrdinalIgnoreCase);
    }

    public static TransferActionItemCheckpoint FreezeItem(TransferActionItemCheckpoint item)
        => item with
        {
            SourceStreams = FreezeStreams(item.SourceStreams),
            DestinationStreams = FreezeStreams(item.DestinationStreams),
            DestinationEvidence = FreezeEvidence(item.DestinationEvidence),
            SourceEvidence = FreezeEvidence(item.SourceEvidence)
        };

    private static TransferFileStreamsSnapshot? FreezeStreams(TransferFileStreamsSnapshot? snapshot)
        => snapshot is null
            ? null
            : new TransferFileStreamsSnapshot(
                snapshot.EnumerationSupported,
                snapshot.AlternateStreams.ToImmutableDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase));

    private static FileOperationTransferUndoEvidence? FreezeEvidence(FileOperationTransferUndoEvidence? evidence)
        => evidence is null
            ? null
            : new FileOperationTransferUndoEvidence(
                evidence.Objects.ToImmutableArray(),
                evidence.StreamSets
                    .Select(set => set with { Streams = set.Streams.ToImmutableArray() })
                    .ToImmutableArray());
}

internal sealed record TransferQueueTaskDefinition(
    Guid Id,
    FileOperationCommandKind Kind,
    SelectionResult Selection,
    string DestinationDirectory,
    bool CreateDestinationDirectory,
    IReadOnlyList<TransferPlanAction> Actions,
    FileOperationOriginSnapshot? Origin,
    bool RecordDragCopyUndo,
    Action? CompletionCallback,
    DateTimeOffset RegisteredAt,
    IReadOnlyList<TransferQueueDraftTarget>? OriginTargets = null,
    int? DraftGeneration = null,
    bool IsImmediateOperation = false,
    bool CanRetry = true,
    string? OperationNameOverride = null,
    bool AllowDestinationOverrideForExecution = false,
    FileOperationClipboardTransfer? PasteClipboard = null,
    bool RequestCompactPresentationOnStart = false,
    TransferQueueTaskOrigin OriginKind = TransferQueueTaskOrigin.Other);

internal sealed record TransferQueueDraftTarget(
    string SourcePath,
    FileOperationOriginSnapshot? Origin,
    bool IsMarked,
    IReadOnlyList<TransferQueueDraftTargetOrigin>? AdditionalOrigins = null)
{
    internal IEnumerable<TransferQueueDraftTargetOrigin> AllOrigins()
    {
        yield return new TransferQueueDraftTargetOrigin(Origin, IsMarked);
        if (AdditionalOrigins is not null)
        {
            foreach (TransferQueueDraftTargetOrigin origin in AdditionalOrigins)
            {
                yield return origin;
            }
        }
    }

    internal bool HasMarkedOrigin => AllOrigins().Any(origin => origin.IsMarked);
    internal bool HasReadOnlyOrigin => AllOrigins().Any(origin => origin.Origin?.IsReadOnly == true);
}

internal sealed record TransferQueueDraftTargetOrigin(
    FileOperationOriginSnapshot? Origin,
    bool IsMarked);

internal sealed record TransferQueueTaskView(
    Guid Id,
    string OperationName,
    TransferQueueTaskStatus Status,
    string SourceSummary,
    string DestinationDirectory,
    string? CurrentPath,
    int ProcessedItems,
    int TotalItems,
    int Attempt,
    string? ResultMessage,
    string ExecutionLog,
    TransferQueueProgressPhase Phase,
    long? CurrentFileBytes,
    long? CurrentFileTotalBytes,
    int? CurrentFilePercent,
    long? TaskBytes,
    long? TaskTotalBytes,
    IReadOnlyList<string>? SourcePaths = null,
    DateTimeOffset? RegisteredAt = null,
    bool DestinationNeedsCreate = false,
    DateTimeOffset? CurrentAttemptStartedAt = null,
    IReadOnlyList<TransferQueueAttemptView>? Attempts = null,
    string CurrentAttemptLog = "",
    TransferQueueDraftStage? DraftStage = null,
    int? DraftGeneration = null,
    bool IsImmediateOperation = false,
    bool CanRetry = true,
    int? SuccessfulItems = null,
    bool RequestCompactPresentationOnStart = false,
    TransferQueueTaskOrigin OriginKind = TransferQueueTaskOrigin.Other,
    TransferQueueStopReason StopReason = TransferQueueStopReason.None);

internal sealed record TransferQueueAttemptView(
    int Attempt,
    DateTimeOffset? StartedAt,
    DateTimeOffset CompletedAt,
    TransferQueueTaskStatus Status,
    int ProcessedItems,
    int TotalItems,
    long? TaskBytes,
    long? TaskTotalBytes,
    string? ResultMessage,
    string ExecutionLog,
    int? SuccessfulItems = null,
    string? PresentationResultMessage = null);

internal sealed class TransferQueueDraftState
{
    internal TransferQueueDraftState(Guid id, FileOperationCommandKind kind, DateTimeOffset registeredAt)
    {
        Id = id;
        Kind = kind;
        RegisteredAt = registeredAt;
    }

    internal Guid Id { get; }
    internal FileOperationCommandKind Kind { get; set; }
    internal DateTimeOffset RegisteredAt { get; }
    internal string DestinationDirectory { get; set; } = string.Empty;
    internal bool DestinationNeedsCreate { get; set; }
    internal bool RecordDragCopyUndo { get; set; }
    internal int Generation { get; set; }
    internal TransferQueueDraftStage Stage { get; set; } = TransferQueueDraftStage.Held;
    internal List<TransferQueueDraftTarget> Targets { get; } = [];

    internal TransferQueueDraftState Clone()
    {
        var clone = new TransferQueueDraftState(Id, Kind, RegisteredAt)
        {
            DestinationDirectory = DestinationDirectory,
            DestinationNeedsCreate = DestinationNeedsCreate,
            RecordDragCopyUndo = RecordDragCopyUndo,
            Generation = Generation,
            Stage = Stage
        };
        clone.Targets.AddRange(Targets);
        return clone;
    }

    internal TransferQueueTaskView ToView()
    {
        string operation = Kind == FileOperationCommandKind.Move
            ? UiText.Get("application.file_operation.action.move")
            : UiText.Get("application.file_operation.action.copy");
        string destination = string.IsNullOrWhiteSpace(DestinationDirectory)
            ? UiText.Get("application.transfer_queue.destination_unset")
            : DestinationDirectory;
        return new TransferQueueTaskView(
            Id,
            operation,
            TransferQueueTaskStatus.Registered,
            Targets.Count == 0 ? UiText.Get("application.transfer_queue.targets_unset") : UiText.Format("application.transfer_queue.item_count", Targets.Count),
            destination,
            null,
            0,
            Targets.Count,
            0,
            Targets.Count == 0 ? UiText.Get("application.transfer_queue.draft_target_required") : null,
            string.Empty,
            TransferQueueProgressPhase.Registered,
            null,
            null,
            null,
            null,
            null,
            Targets.Select(target => target.SourcePath).ToArray(),
            RegisteredAt,
            DestinationNeedsCreate,
            DraftStage: Stage,
            DraftGeneration: Generation);
    }
}

internal sealed class TransferQueueTaskState
{
    private struct ActionAggregate
    {
        public Int128 RawFileSizesSum;
        public Int128 ClampedFileProgressSum;
        public bool HasTransferAction;
        public Int128 TotalKnownBytes;
        public bool IsTotalUnknown;
        public Int128 ProgressBytes;
        public bool IsProgressUnknown;
    }

    private ActionAggregate[] _actionAggregates = Array.Empty<ActionAggregate>();
    private int _transferActionCount;
    private int _unknownTotalActionCount;
    private int _unknownProgressActionCount;
    private Int128 _taskTotalBytesSum;
    private Int128 _taskProgressBytesSum;

    internal TransferQueueTaskState(TransferQueueTaskDefinition definition)
    {
        Definition = definition;
        Status = TransferQueueTaskStatus.Queued;
        RebuildAllByteProgress(this);
    }

    internal TransferQueueTaskDefinition Definition { get; set; }
    internal TransferQueueTaskStatus Status { get; set; }
    internal int ProcessedItems { get; set; }
    internal int TotalItems => Definition.Actions.Count;
    internal string? CurrentPath { get; set; }
    internal string? ResultMessage { get; set; }
    internal string? PresentationResultMessage { get; set; }
    internal TransferQueueProgressPhase Phase { get; set; } = TransferQueueProgressPhase.Queued;
    internal long? CurrentFileBytes { get; set; }
    internal long? CurrentFileTotalBytes { get; set; }
    internal int? CurrentFilePercent { get; set; }
    internal long? TaskBytes { get; set; }
    internal long? TaskTotalBytes { get; set; }
    internal int Attempt { get; set; } = 1;
    internal DateTimeOffset? CurrentAttemptStartedAt { get; set; }
    internal TransferAttemptCancellation? Cancellation { get; set; }
    internal long? CancellationAcceptedAtTimestamp { get; set; }
    internal bool UserStopRequested { get; set; }
    internal bool UserAbortRequested { get; set; }
    internal bool PriorityInterruptRequested { get; set; }
    internal TransferQueueStopReason StopReason { get; set; }
    internal bool CompletionCallbackInvoked { get; set; }
    internal bool MergeCleanupPending { get; set; }
    internal bool CancellationEngineStoppedRecorded { get; set; }
    internal bool CancellationVerificationStarted { get; set; }
    internal bool CancellationVerificationFinished { get; set; }
    internal HashSet<int> CompletedActionIndexes { get; } = new();
    internal HashSet<int> ExplicitlySkippedActionIndexes { get; } = new();
    internal Dictionary<int, Dictionary<string, long>> ActionFileSizes { get; } = new();
    internal HashSet<int> ActionFileManifestComplete { get; } = new();
    internal Dictionary<int, Dictionary<string, long>> ActionMeasuredFileSizes { get; } = new();
    internal Dictionary<int, Dictionary<string, long>> ActionFileBytes { get; } = new();
    internal HashSet<int> ActionByteProgressUnknown { get; } = new();
    internal Dictionary<int, TransferMoveFinalizationEvidence> MoveFinalizationEvidence { get; } = new();
    internal StringBuilder ExecutionLog { get; } = new();
    internal StringBuilder CurrentAttemptLog { get; } = new();
    internal List<TransferQueueAttemptView> Attempts { get; } = [];

    internal TransferQueueTaskView ToView()
        => new(
            Definition.Id,
            Definition.OperationNameOverride
                ?? (Definition.Kind == FileOperationCommandKind.Move
                    ? UiText.Get("application.file_operation.action.move")
                    : UiText.Get("application.file_operation.action.copy")),
            Status,
            Definition.Selection.Count == 1
                ? Path.GetFileName(Definition.Selection.FullPaths[0])
                : UiText.Format("application.transfer_queue.item_count", Definition.Selection.Count),
            Definition.DestinationDirectory,
            CurrentPath,
            ProcessedItems,
            TotalItems,
            Attempt,
            PresentationResultMessage ?? ResultMessage,
            ExecutionLog.ToString(),
            Phase,
            CurrentFileBytes,
            CurrentFileTotalBytes,
            CurrentFilePercent,
            TaskBytes,
            TaskTotalBytes,
            Definition.Selection.FullPaths,
            Definition.RegisteredAt,
            Definition.CreateDestinationDirectory,
            CurrentAttemptStartedAt,
            Array.AsReadOnly(Attempts.Select(static attempt => attempt with
            {
                ResultMessage = attempt.PresentationResultMessage ?? attempt.ResultMessage
            }).ToArray()),
            CurrentAttemptLog.ToString(),
            IsImmediateOperation: Definition.IsImmediateOperation,
            CanRetry: Definition.CanRetry,
            SuccessfulItems: CompletedActionIndexes.Count,
            RequestCompactPresentationOnStart: Definition.RequestCompactPresentationOnStart,
            OriginKind: Definition.OriginKind,
            StopReason: StopReason);

    internal void AppendExecutionLog(string line, bool includeInCurrentAttempt = true)
    {
        ExecutionLog.Append(line);
        if (ExecutionLog.Length > 48 * 1024)
        {
            ExecutionLog.Remove(0, ExecutionLog.Length - 48 * 1024);
        }
        if (includeInCurrentAttempt)
        {
            CurrentAttemptLog.Append(line);
            if (CurrentAttemptLog.Length > 48 * 1024)
            {
                CurrentAttemptLog.Remove(0, CurrentAttemptLog.Length - 48 * 1024);
            }
        }
    }

    internal void FinalizeAttempt(DateTimeOffset completedAt)
    {
        if (Attempts.Any(item => item.Attempt == Attempt))
        {
            return;
        }
        Attempts.Add(new TransferQueueAttemptView(
            Attempt,
            CurrentAttemptStartedAt,
            completedAt,
            Status,
            ProcessedItems,
            TotalItems,
            TaskBytes,
            TaskTotalBytes,
            ResultMessage,
            CurrentAttemptLog.ToString(),
            SuccessfulItems: CompletedActionIndexes.Count,
            PresentationResultMessage: PresentationResultMessage));
        CurrentAttemptLog.Clear();
    }

    internal void AppendUiTerminalApplied(string line)
    {
        AppendExecutionLog(line, includeInCurrentAttempt: false);
        int index = Attempts.FindLastIndex(item => item.Attempt == Attempt);
        if (index >= 0)
        {
            TransferQueueAttemptView attempt = Attempts[index];
            Attempts[index] = attempt with { ExecutionLog = attempt.ExecutionLog + line };
        }
    }

    internal void AppendAttemptLog(int attempt, string line)
    {
        AppendExecutionLog(line, includeInCurrentAttempt: false);
        int index = Attempts.FindLastIndex(item => item.Attempt == attempt);
        if (index >= 0)
        {
            TransferQueueAttemptView finalized = Attempts[index];
            Attempts[index] = finalized with { ExecutionLog = finalized.ExecutionLog + line };
            return;
        }

        if (Attempt == attempt)
        {
            CurrentAttemptLog.Append(line);
            if (CurrentAttemptLog.Length > 48 * 1024)
            {
                CurrentAttemptLog.Remove(0, CurrentAttemptLog.Length - 48 * 1024);
            }
        }
    }

    internal static long? CalculateTaskTotalBytes(TransferQueueTaskState task)
    {
        long total = 0;
        bool hasTransferAction = false;
        for (int index = 0; index < task.Definition.Actions.Count; index++)
        {
            TransferPlanAction action = task.Definition.Actions[index];
            if (action.Skip || task.ExplicitlySkippedActionIndexes.Contains(index) || action.IsDirectoryMergeRoot)
            {
                continue;
            }

            hasTransferAction = true;
            if (action.SourceSnapshot.IsReparsePoint)
            {
                continue;
            }
            if (action.IsDirectory)
            {
                if (!task.ActionFileManifestComplete.Contains(index)
                    || !task.ActionFileSizes.TryGetValue(index, out Dictionary<string, long>? directoryFiles))
                {
                    return null;
                }
                total = checked(total + directoryFiles.Values.Sum());
                continue;
            }

            if (task.ActionFileSizes.TryGetValue(index, out Dictionary<string, long>? fileSizes))
            {
                total = checked(total + fileSizes.Values.Sum());
            }
            else if (action.SourceSnapshot.Exists && action.SourceSnapshot.Length >= 0)
            {
                total = checked(total + action.SourceSnapshot.Length);
            }
            else
            {
                return null;
            }
        }
        return hasTransferAction && total > 0 ? total : null;
    }

    internal static long? CalculateTaskBytes(TransferQueueTaskState task)
    {
        long total = 0;
        for (int index = 0; index < task.Definition.Actions.Count; index++)
        {
            TransferPlanAction action = task.Definition.Actions[index];
            if (action.Skip || task.ExplicitlySkippedActionIndexes.Contains(index) || action.IsDirectoryMergeRoot)
            {
                continue;
            }
            if (task.CompletedActionIndexes.Contains(index))
            {
                total = checked(total + (ActionTotalBytes(task, index) ?? 0));
                continue;
            }
            if (task.ActionByteProgressUnknown.Contains(index))
            {
                return null;
            }
            if (!task.ActionFileBytes.TryGetValue(index, out Dictionary<string, long>? fileProgress))
            {
                continue;
            }
            if (task.ActionFileSizes.TryGetValue(index, out Dictionary<string, long>? fileSizes))
            {
                foreach ((string path, long transferred) in fileProgress)
                {
                    if (fileSizes.TryGetValue(path, out long size))
                    {
                        total = checked(total + Math.Clamp(transferred, 0, size));
                    }
                }
            }
        }
        return total;
    }

    internal static long? ActionTotalBytes(TransferQueueTaskState task, int actionIndex)
    {
        if (actionIndex < 0 || actionIndex >= task.Definition.Actions.Count)
        {
            return null;
        }
        TransferPlanAction action = task.Definition.Actions[actionIndex];
        if (action.Skip || action.IsDirectoryMergeRoot)
        {
            return 0;
        }
        if (action.SourceSnapshot.IsReparsePoint)
        {
            return 0;
        }
        if (task.ActionFileSizes.TryGetValue(actionIndex, out Dictionary<string, long>? fileSizes))
        {
            if (action.IsDirectory && !task.ActionFileManifestComplete.Contains(actionIndex))
            {
                return null;
            }
            return fileSizes.Values.Sum();
        }
        return !action.IsDirectory && action.SourceSnapshot.Exists && action.SourceSnapshot.Length >= 0
            ? action.SourceSnapshot.Length
            : null;
    }

    internal static string NormalizeProgressPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    internal static void RecalculateByteProgress(TransferQueueTaskState task)
    {
        task.TaskTotalBytes = CalculateTaskTotalBytes(task);
        task.TaskBytes = CalculateTaskBytes(task);
    }

    internal static void RebuildAllByteProgress(TransferQueueTaskState task)
    {
        int count = task.Definition.Actions.Count;
        task._actionAggregates = count == 0 ? Array.Empty<ActionAggregate>() : new ActionAggregate[count];
        task._transferActionCount = 0;
        task._unknownTotalActionCount = 0;
        task._unknownProgressActionCount = 0;
        task._taskTotalBytesSum = 0;
        task._taskProgressBytesSum = 0;

        for (int index = 0; index < count; index++)
        {
            Int128 rawSizesSum = 0;
            if (task.ActionFileSizes.TryGetValue(index, out Dictionary<string, long>? sizes))
            {
                foreach (long size in sizes.Values)
                {
                    rawSizesSum += size;
                }
            }

            Int128 clampedProgressSum = 0;
            if (sizes is not null && task.ActionFileBytes.TryGetValue(index, out Dictionary<string, long>? fileProgress))
            {
                foreach ((string path, long transferred) in fileProgress)
                {
                    if (sizes.TryGetValue(path, out long size))
                    {
                        clampedProgressSum += Math.Clamp(transferred, 0, size);
                    }
                }
            }

            ActionAggregate next = ComputeActionAggregate(task, index, rawSizesSum, clampedProgressSum);
            task._actionAggregates[index] = next;
            AddContribution(task, in next);
        }

        PublishByteProgress(task);
    }

    internal static void RebuildActionByteProgress(
        TransferQueueTaskState task,
        int actionIndex,
        Int128? precomputedRawSizesSum = null,
        Int128? precomputedClampedProgressSum = null)
    {
        if (actionIndex < 0 || actionIndex >= task._actionAggregates.Length)
        {
            RebuildAllByteProgress(task);
            return;
        }

        Int128 rawSizesSum;
        if (precomputedRawSizesSum is { } rawSum)
        {
            rawSizesSum = rawSum;
        }
        else
        {
            rawSizesSum = 0;
            if (task.ActionFileSizes.TryGetValue(actionIndex, out Dictionary<string, long>? sizes))
            {
                foreach (long size in sizes.Values)
                {
                    rawSizesSum += size;
                }
            }
        }

        Int128 clampedProgressSum;
        if (precomputedClampedProgressSum is { } progressSum)
        {
            clampedProgressSum = progressSum;
        }
        else
        {
            clampedProgressSum = 0;
            if (task.ActionFileSizes.TryGetValue(actionIndex, out Dictionary<string, long>? sizesForProgress)
                && task.ActionFileBytes.TryGetValue(actionIndex, out Dictionary<string, long>? fileProgress))
            {
                foreach ((string path, long transferred) in fileProgress)
                {
                    if (sizesForProgress.TryGetValue(path, out long size))
                    {
                        clampedProgressSum += Math.Clamp(transferred, 0, size);
                    }
                }
            }
        }

        SubtractContribution(task, in task._actionAggregates[actionIndex]);
        ActionAggregate next = ComputeActionAggregate(task, actionIndex, rawSizesSum, clampedProgressSum);
        task._actionAggregates[actionIndex] = next;
        AddContribution(task, in next);
        PublishByteProgress(task);
    }

    internal static void ApplyFileProgressDelta(
        TransferQueueTaskState task,
        int actionIndex,
        long oldFileSize,
        long newFileSize,
        long oldClampedProgress,
        long newClampedProgress)
    {
        if (actionIndex < 0 || actionIndex >= task._actionAggregates.Length)
        {
            RebuildAllByteProgress(task);
            return;
        }

        ref ActionAggregate current = ref task._actionAggregates[actionIndex];
        Int128 nextRawSizesSum = current.RawFileSizesSum - oldFileSize + newFileSize;
        Int128 nextClampedProgressSum = current.ClampedFileProgressSum - oldClampedProgress + newClampedProgress;

        SubtractContribution(task, in current);
        current = ComputeActionAggregate(task, actionIndex, nextRawSizesSum, nextClampedProgressSum);
        AddContribution(task, in current);
        PublishByteProgress(task);
    }

    private static ActionAggregate ComputeActionAggregate(
        TransferQueueTaskState task,
        int actionIndex,
        Int128 rawSizesSum,
        Int128 clampedProgressSum)
    {
        TransferPlanAction action = task.Definition.Actions[actionIndex];
        if (action.Skip || task.ExplicitlySkippedActionIndexes.Contains(actionIndex) || action.IsDirectoryMergeRoot)
        {
            return new ActionAggregate
            {
                RawFileSizesSum = rawSizesSum,
                ClampedFileProgressSum = clampedProgressSum,
                HasTransferAction = false
            };
        }

        Int128 totalKnownBytes = 0;
        bool isTotalUnknown = false;
        if (!action.SourceSnapshot.IsReparsePoint)
        {
            if (action.IsDirectory)
            {
                if (!task.ActionFileManifestComplete.Contains(actionIndex)
                    || !task.ActionFileSizes.ContainsKey(actionIndex))
                {
                    isTotalUnknown = true;
                }
                else
                {
                    totalKnownBytes = rawSizesSum;
                }
            }
            else if (task.ActionFileSizes.ContainsKey(actionIndex))
            {
                totalKnownBytes = rawSizesSum;
            }
            else if (action.SourceSnapshot.Exists && action.SourceSnapshot.Length >= 0)
            {
                totalKnownBytes = action.SourceSnapshot.Length;
            }
            else
            {
                isTotalUnknown = true;
            }
        }

        Int128 progressBytes = 0;
        bool isProgressUnknown = false;
        if (task.CompletedActionIndexes.Contains(actionIndex))
        {
            if (action.SourceSnapshot.IsReparsePoint)
            {
                progressBytes = 0;
            }
            else if (task.ActionFileSizes.ContainsKey(actionIndex))
            {
                progressBytes = action.IsDirectory && !task.ActionFileManifestComplete.Contains(actionIndex)
                    ? 0
                    : rawSizesSum;
            }
            else
            {
                progressBytes = !action.IsDirectory && action.SourceSnapshot.Exists && action.SourceSnapshot.Length >= 0
                    ? action.SourceSnapshot.Length
                    : 0;
            }
        }
        else if (task.ActionByteProgressUnknown.Contains(actionIndex))
        {
            isProgressUnknown = true;
        }
        else if (task.ActionFileBytes.ContainsKey(actionIndex) && task.ActionFileSizes.ContainsKey(actionIndex))
        {
            progressBytes = clampedProgressSum;
        }

        return new ActionAggregate
        {
            RawFileSizesSum = rawSizesSum,
            ClampedFileProgressSum = clampedProgressSum,
            HasTransferAction = true,
            TotalKnownBytes = totalKnownBytes,
            IsTotalUnknown = isTotalUnknown,
            ProgressBytes = progressBytes,
            IsProgressUnknown = isProgressUnknown
        };
    }

    private static void AddContribution(TransferQueueTaskState task, in ActionAggregate aggregate)
    {
        if (!aggregate.HasTransferAction)
        {
            return;
        }

        task._transferActionCount++;
        if (aggregate.IsTotalUnknown)
        {
            task._unknownTotalActionCount++;
        }
        else
        {
            task._taskTotalBytesSum += aggregate.TotalKnownBytes;
        }

        if (aggregate.IsProgressUnknown)
        {
            task._unknownProgressActionCount++;
        }
        else
        {
            task._taskProgressBytesSum += aggregate.ProgressBytes;
        }
    }

    private static void SubtractContribution(TransferQueueTaskState task, in ActionAggregate aggregate)
    {
        if (!aggregate.HasTransferAction)
        {
            return;
        }

        task._transferActionCount--;
        if (aggregate.IsTotalUnknown)
        {
            task._unknownTotalActionCount--;
        }
        else
        {
            task._taskTotalBytesSum -= aggregate.TotalKnownBytes;
        }

        if (aggregate.IsProgressUnknown)
        {
            task._unknownProgressActionCount--;
        }
        else
        {
            task._taskProgressBytesSum -= aggregate.ProgressBytes;
        }
    }

    private static void PublishByteProgress(TransferQueueTaskState task)
    {
        if (task._taskTotalBytesSum > long.MaxValue)
        {
            task.TaskTotalBytes = CalculateTaskTotalBytes(task);
        }
        else
        {
            task.TaskTotalBytes = task._transferActionCount > 0
                && task._unknownTotalActionCount == 0
                && task._taskTotalBytesSum > 0
                    ? (long)task._taskTotalBytesSum
                    : null;
        }

        if (task._taskProgressBytesSum > long.MaxValue)
        {
            task.TaskBytes = CalculateTaskBytes(task);
        }
        else
        {
            task.TaskBytes = task._unknownProgressActionCount == 0
                ? (long)task._taskProgressBytesSum
                : null;
        }
    }
}

/// <summary>
/// One attempt's cancellation lifetime. Token callbacks are always dispatched asynchronously
/// and the source is not disposed until an accepted signal has finished.
/// </summary>
internal sealed class TransferAttemptCancellation : IDisposable
{
    private readonly object _sync = new();
    private readonly CancellationTokenSource _source = new();
    private bool _accepted;
    private bool _disposeRequested;
    private bool _disposed;
    private Task? _signalTask;

    public CancellationToken Token => _source.Token;
    public bool IsCancellationRequested => _source.IsCancellationRequested;
    public bool IsAccepted { get { lock (_sync) return _accepted; } }

    public bool TryAccept()
    {
        lock (_sync)
        {
            if (_accepted || _disposeRequested || _disposed)
            {
                return false;
            }
            _accepted = true;
            return true;
        }
    }

    public Task StartAcceptedSignal()
    {
        lock (_sync)
        {
            if (!_accepted)
            {
                return Task.CompletedTask;
            }
            if (_signalTask is not null)
            {
                return _signalTask;
            }
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            _signalTask = _source.CancelAsync();
            _ = _signalTask.ContinueWith(
                _ => DisposeIfRequested(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return _signalTask;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposeRequested = true;
            if (_accepted && _signalTask is null)
            {
                // Cancel() accepted the request under the queue lock; its caller will start it
                // as soon as it leaves that lock.
                return;
            }
            if (_signalTask is { IsCompleted: false })
            {
                return;
            }
            DisposeSourceLocked();
        }
    }

    private void DisposeIfRequested()
    {
        lock (_sync)
        {
            if (_disposeRequested)
            {
                DisposeSourceLocked();
            }
        }
    }

    private void DisposeSourceLocked()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _source.Dispose();
    }
}

/// <summary>
/// Copy／Moveの受付時スナップショットと実行順を所有する非永続キュー。
/// UI更新と物理実行は呼出側のApplication coordinatorに委ねる。
/// </summary>
internal sealed class TransferQueueApplicationCoordinator
{
    private readonly record struct PendingEntry(Guid TaskId, int Attempt);

    private readonly object _sync = new();
    private readonly Dictionary<Guid, TransferQueueTaskState> _tasks = new();
    private readonly Dictionary<Guid, TransferQueueDraftState> _drafts = new();
    private readonly List<Guid> _draftOrder = new();
    private readonly Dictionary<FileOperationCommandKind, Guid> _editingDraftIds = new();
    private readonly Queue<PendingEntry> _pending = new();
    private readonly List<Guid> _registeredOrder = new();
    private readonly List<TransferQueueTaskView> _operationResultHistory = new();
    private readonly HashSet<(Guid TaskId, int Attempt)> _uiTerminalApplied = new();
    private bool _shutdownRequested;

    public IReadOnlyList<Action> CancelAllForShutdown()
    {
        List<Action> completionCallbacks = [];
        List<(Guid TaskId, int Attempt, TransferAttemptCancellation Cancellation)> cancellations = [];
        lock (_sync)
        {
            _shutdownRequested = true;
            foreach (TransferQueueTaskState task in _tasks.Values)
            {
                if (task.Status == TransferQueueTaskStatus.Queued)
                {
                    task.Status = TransferQueueTaskStatus.Canceled;
                    task.Phase = TransferQueueProgressPhase.Canceled;
                    task.ResultMessage = "アプリ終了のため待機中に中断されました。";
                    task.PresentationResultMessage = UiText.Get("application.transfer_queue.shutdown_queued_interrupted");
                    task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} {task.ResultMessage}{Environment.NewLine}");
                    DateTimeOffset completedAt = DateTimeOffset.UtcNow;
                    task.AppendExecutionLog($"{completedAt.ToLocalTime():HH:mm:ss.fff} T5 終端結果確定 / attempt={task.Attempt} / {task.Status} / {task.ProcessedItems}/{task.TotalItems}{Environment.NewLine}");
                    task.FinalizeAttempt(completedAt);
                    if (task.Definition.CompletionCallback is { } callback)
                    {
                        completionCallbacks.Add(callback);
                    }
                }
                else if (task.Status == TransferQueueTaskStatus.Running
                    && task.Cancellation is { } cancellation
                    && cancellation.TryAccept())
                {
                    task.Phase = TransferQueueProgressPhase.Canceling;
                    long requestedAt = Stopwatch.GetTimestamp();
                    task.CancellationAcceptedAtTimestamp = Stopwatch.GetTimestamp();
                    cancellations.Add((task.Definition.Id, task.Attempt, cancellation));
                    task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T0 終了時中断受付 / T1 キュー状態確定 / attempt={task.Attempt} / T0→T1 {Stopwatch.GetElapsedTime(requestedAt).TotalMilliseconds:F1} ms{Environment.NewLine}");
                }
            }
        }

        foreach ((Guid taskId, int attempt, TransferAttemptCancellation cancellation) in cancellations)
        {
            StartCancellationSignal(taskId, attempt, cancellation);
        }
        return completionCallbacks;
    }

    public bool HasActiveTasks
    {
        get
        {
            lock (_sync)
            {
                return _tasks.Values.Any(task => task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running);
            }
        }
    }

    public bool HasActiveManagerTasks
    {
        get
        {
            lock (_sync)
            {
                return _tasks.Values.Any(task => task.Definition.OriginKind == TransferQueueTaskOrigin.ManagerRegistration
                    && task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running);
            }
        }
    }

    public bool HasRunnableTasks
    {
        get
        {
            lock (_sync)
            {
                return !_tasks.Values.Any(task => task.Status == TransferQueueTaskStatus.Stopped
                        && task.StopReason == TransferQueueStopReason.AwaitingDecision)
                    && _tasks.Values.Any(task => task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running);
            }
        }
    }

    public bool HasActiveOrdinaryCopyMove
    {
        get
        {
            lock (_sync)
            {
                return _tasks.Values.Any(task => task.Definition.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove
                    && task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running);
            }
        }
    }

    public IReadOnlyList<TransferQueueTaskView> RegisteredDraftsSnapshot()
    {
        lock (_sync)
        {
            return _draftOrder.Where(_drafts.ContainsKey).Select(id => _drafts[id].ToView()).ToArray();
        }
    }

    public IReadOnlyList<TransferQueueDraftState> EditingDraftsSnapshot()
    {
        lock (_sync)
        {
            return _draftOrder
                .Where(id => _drafts.TryGetValue(id, out TransferQueueDraftState? draft)
                    && draft.Stage == TransferQueueDraftStage.Editing)
                .Select(id => _drafts[id].Clone())
                .ToArray();
        }
    }

    public IReadOnlyList<TransferQueueDraftState> HeldDraftsSnapshot()
    {
        lock (_sync)
        {
            return _draftOrder
                .Where(id => _drafts.TryGetValue(id, out TransferQueueDraftState? draft)
                    && draft.Stage == TransferQueueDraftStage.Held)
                .Select(id => _drafts[id].Clone())
                .ToArray();
        }
    }

    public bool TryGetEditingDraft(FileOperationCommandKind kind, out TransferQueueDraftState? draft)
    {
        lock (_sync)
        {
            if (_editingDraftIds.TryGetValue(kind, out Guid id)
                && _drafts.TryGetValue(id, out TransferQueueDraftState? found)
                && found.Stage == TransferQueueDraftStage.Editing
                && found.Kind == kind)
            {
                draft = found.Clone();
                return true;
            }

            _editingDraftIds.Remove(kind);
            draft = null;
            return false;
        }
    }

    public bool TryCreateOrAppendEditingDraft(
        Guid newId,
        FileOperationCommandKind kind,
        IReadOnlyList<TransferQueueDraftTarget> targets,
        bool recordDragCopyUndo,
        out TransferQueueDraftState? draft,
        out bool created)
    {
        ArgumentNullException.ThrowIfNull(targets);
        lock (_sync)
        {
            if (_shutdownRequested || kind is not (FileOperationCommandKind.Copy or FileOperationCommandKind.Move))
            {
                draft = null;
                created = false;
                return false;
            }

            if (_editingDraftIds.TryGetValue(kind, out Guid editingId)
                && _drafts.TryGetValue(editingId, out TransferQueueDraftState? existing)
                && existing.Stage == TransferQueueDraftStage.Editing
                && existing.Kind == kind)
            {
                AppendDraftTargetsLocked(existing, targets);
                existing.Generation++;
                draft = existing.Clone();
                created = false;
                return true;
            }

            _editingDraftIds.Remove(kind);
            if (newId == Guid.Empty || _tasks.ContainsKey(newId) || _drafts.ContainsKey(newId))
            {
                draft = null;
                created = false;
                return false;
            }

            TransferQueueDraftState next = new(newId, kind, DateTimeOffset.UtcNow)
            {
                RecordDragCopyUndo = recordDragCopyUndo,
                Stage = TransferQueueDraftStage.Editing
            };
            AppendDraftTargetsLocked(next, targets);
            next.Generation++;
            _drafts.Add(newId, next);
            _draftOrder.Add(newId);
            _editingDraftIds[kind] = newId;
            draft = next.Clone();
            created = true;
            return true;
        }
    }

    public bool TryHoldDraft(Guid id)
    {
        lock (_sync)
        {
            if (!_drafts.TryGetValue(id, out TransferQueueDraftState? draft))
            {
                return false;
            }
            if (draft.Stage == TransferQueueDraftStage.Held)
            {
                return true;
            }

            draft.Stage = TransferQueueDraftStage.Held;
            draft.Generation++;
            if (_editingDraftIds.TryGetValue(draft.Kind, out Guid editingId) && editingId == id)
            {
                _editingDraftIds.Remove(draft.Kind);
            }
            return true;
        }
    }

    public bool TryGetDraft(Guid id, out TransferQueueDraftState? draft)
    {
        lock (_sync)
        {
            draft = _drafts.TryGetValue(id, out TransferQueueDraftState? found) ? found.Clone() : null;
            return draft is not null;
        }
    }

    public bool TryBeginEditingDraft(Guid id, int? expectedGeneration, out TransferQueueDraftState? draft)
    {
        lock (_sync)
        {
            if (_shutdownRequested
                || !_drafts.TryGetValue(id, out TransferQueueDraftState? current)
                || _tasks.ContainsKey(id)
                || (expectedGeneration is { } generation && current.Generation != generation))
            {
                draft = null;
                return false;
            }

            HoldActiveEditingDraftsLocked(exceptId: id);

            if (current.Stage != TransferQueueDraftStage.Editing)
            {
                current.Stage = TransferQueueDraftStage.Editing;
                current.Generation++;
            }
            _editingDraftIds[current.Kind] = id;
            draft = current.Clone();
            return true;
        }
    }

    public bool TryCreateDraft(
        Guid id,
        FileOperationCommandKind kind,
        IReadOnlyList<TransferQueueDraftTarget> targets,
        bool recordDragCopyUndo,
        out TransferQueueTaskView? view)
        => TryCreateDraft(id, kind, targets, recordDragCopyUndo, string.Empty, false, out view);

    public bool TryCreateDraft(
        Guid id,
        FileOperationCommandKind kind,
        IReadOnlyList<TransferQueueDraftTarget> targets,
        bool recordDragCopyUndo,
        string destinationDirectory,
        bool destinationNeedsCreate,
        out TransferQueueTaskView? view)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(destinationDirectory);
        if (!TryNormalizeDraftTargets(targets, out TransferQueueDraftTarget[] normalizedTargets))
        {
            view = null;
            return false;
        }
        lock (_sync)
        {
            if (_shutdownRequested || id == Guid.Empty || _tasks.ContainsKey(id) || _drafts.ContainsKey(id)
                || kind is not (FileOperationCommandKind.Copy or FileOperationCommandKind.Move))
            {
                view = null;
                return false;
            }

            TransferQueueDraftState draft = new(id, kind, DateTimeOffset.UtcNow)
            {
                RecordDragCopyUndo = recordDragCopyUndo,
                DestinationDirectory = destinationDirectory,
                DestinationNeedsCreate = !string.IsNullOrWhiteSpace(destinationDirectory) && destinationNeedsCreate
            };
            draft.Targets.AddRange(normalizedTargets);
            draft.Generation++;
            _drafts.Add(id, draft);
            _draftOrder.Add(id);
            view = draft.ToView();
            return true;
        }
    }

    public bool TryUpdateDraft(
        Guid id,
        int expectedGeneration,
        FileOperationCommandKind kind,
        IReadOnlyList<TransferQueueDraftTarget> targets,
        string destinationDirectory,
        bool destinationNeedsCreate,
        out TransferQueueTaskView? view)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(destinationDirectory);
        if (kind is not (FileOperationCommandKind.Copy or FileOperationCommandKind.Move)
            || !TryNormalizeDraftTargets(targets, out TransferQueueDraftTarget[] normalizedTargets))
        {
            view = null;
            return false;
        }

        lock (_sync)
        {
            if (_shutdownRequested
                || !_drafts.TryGetValue(id, out TransferQueueDraftState? current)
                || _tasks.ContainsKey(id)
                || current.Stage != TransferQueueDraftStage.Held
                || current.Generation != expectedGeneration)
            {
                view = null;
                return false;
            }

            current.Targets.Clear();
            current.Targets.AddRange(normalizedTargets);
            current.Kind = kind;
            current.DestinationDirectory = destinationDirectory;
            current.DestinationNeedsCreate = !string.IsNullOrWhiteSpace(destinationDirectory) && destinationNeedsCreate;
            current.Generation++;
            view = current.ToView();
            return true;
        }
    }

    public bool TryCreateEditingDraft(
        Guid id,
        FileOperationCommandKind kind,
        IReadOnlyList<TransferQueueDraftTarget> targets,
        bool recordDragCopyUndo,
        out TransferQueueTaskView? view)
    {
        ArgumentNullException.ThrowIfNull(targets);
        lock (_sync)
        {
            if (_shutdownRequested
                || id == Guid.Empty
                || _tasks.ContainsKey(id)
                || _drafts.ContainsKey(id)
                || kind is not (FileOperationCommandKind.Copy or FileOperationCommandKind.Move))
            {
                view = null;
                return false;
            }

            HoldActiveEditingDraftsLocked();

            TransferQueueDraftState draft = new(id, kind, DateTimeOffset.UtcNow)
            {
                RecordDragCopyUndo = recordDragCopyUndo,
                Stage = TransferQueueDraftStage.Editing
            };
            AppendDraftTargetsLocked(draft, targets);
            draft.Generation++;
            _drafts.Add(id, draft);
            _draftOrder.Add(id);
            _editingDraftIds[kind] = id;
            view = draft.ToView();
            return true;
        }
    }

    public bool TryAddDraftTargets(
        Guid id,
        IReadOnlyList<TransferQueueDraftTarget> targets,
        out TransferQueueTaskView? view,
        int? expectedGeneration = null)
    {
        ArgumentNullException.ThrowIfNull(targets);
        lock (_sync)
        {
            if (_tasks.ContainsKey(id)
                || !_drafts.TryGetValue(id, out TransferQueueDraftState? draft)
                || draft.Stage is not (TransferQueueDraftStage.Editing or TransferQueueDraftStage.Held)
                || (expectedGeneration is { } generation && draft.Generation != generation))
            {
                view = null;
                return false;
            }
            AppendDraftTargetsLocked(draft, targets);
            draft.Generation++;
            view = draft.ToView();
            return true;
        }
    }

    private void HoldActiveEditingDraftsLocked(Guid? exceptId = null)
    {
        foreach ((FileOperationCommandKind kind, Guid id) in _editingDraftIds.ToArray())
        {
            if (id == exceptId)
            {
                continue;
            }

            if (_drafts.TryGetValue(id, out TransferQueueDraftState? active)
                && active.Stage == TransferQueueDraftStage.Editing)
            {
                active.Stage = TransferQueueDraftStage.Held;
                active.Generation++;
            }

            _editingDraftIds.Remove(kind);
        }
    }

    public bool TryRemoveDraftTargets(Guid id, IReadOnlyCollection<string> paths, out TransferQueueTaskView? view)
    {
        ArgumentNullException.ThrowIfNull(paths);
        HashSet<string> remove = paths.Select(NormalizeDraftPath).Where(static path => path is not null)
            .Select(static path => path!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (_sync)
        {
            if (!_drafts.TryGetValue(id, out TransferQueueDraftState? draft))
            {
                view = null;
                return false;
            }
            draft.Targets.RemoveAll(target => remove.Contains(target.SourcePath));
            draft.Generation++;
            view = draft.ToView();
            return true;
        }
    }

    public bool TrySetDraftOptions(
        Guid id,
        FileOperationCommandKind? kind,
        string? destinationDirectory,
        bool? destinationNeedsCreate,
        out TransferQueueTaskView? view,
        int? expectedGeneration = null)
    {
        lock (_sync)
        {
            if (!_drafts.TryGetValue(id, out TransferQueueDraftState? draft))
            {
                view = null;
                return false;
            }
            if (expectedGeneration is { } generation && draft.Generation != generation)
            {
                view = null;
                return false;
            }
            if (kind is { } nextKind && nextKind is FileOperationCommandKind.Copy or FileOperationCommandKind.Move)
            {
                if (nextKind != draft.Kind
                    && draft.Stage == TransferQueueDraftStage.Editing
                    && _editingDraftIds.TryGetValue(nextKind, out Guid otherEditingId)
                    && otherEditingId != id)
                {
                    view = null;
                    return false;
                }

                FileOperationCommandKind previousKind = draft.Kind;
                draft.Kind = nextKind;
                if (draft.Stage == TransferQueueDraftStage.Editing)
                {
                    if (_editingDraftIds.TryGetValue(previousKind, out Guid previousEditingId)
                        && previousEditingId == id)
                    {
                        _editingDraftIds.Remove(previousKind);
                    }
                    _editingDraftIds[nextKind] = id;
                }
            }
            if (destinationDirectory is not null)
            {
                draft.DestinationDirectory = destinationDirectory;
            }
            if (destinationNeedsCreate is { } needsCreate)
            {
                draft.DestinationNeedsCreate = needsCreate;
            }
            draft.Generation++;
            view = draft.ToView();
            return true;
        }
    }

    public bool TryDeleteDraft(Guid id)
        => TryDeleteRegisteredDrafts([id], expectedGenerations: null);

    public bool TryDeleteRegisteredDrafts(
        IReadOnlyCollection<Guid> ids,
        IReadOnlyDictionary<Guid, int>? expectedGenerations,
        IReadOnlyDictionary<Guid, int>? stoppedAttempts = null)
        => TryDeleteRegisteredDrafts(ids, expectedGenerations, stoppedAttempts, out _);

    public bool TryDeleteRegisteredDrafts(
        IReadOnlyCollection<Guid> ids,
        IReadOnlyDictionary<Guid, int>? expectedGenerations,
        IReadOnlyDictionary<Guid, int>? stoppedAttempts,
        out TransferQueueActionRejectionReason rejectionReason)
    {
        ArgumentNullException.ThrowIfNull(ids);
        rejectionReason = TransferQueueActionRejectionReason.None;
        Guid[] distinctIds = ids.Distinct().ToArray();
        if ((distinctIds.Length == 0 && stoppedAttempts is not { Count: > 0 }) || distinctIds.Length != ids.Count)
        {
            rejectionReason = TransferQueueActionRejectionReason.InvalidSelection;
            return false;
        }

        lock (_sync)
        {
            if (_shutdownRequested)
            {
                rejectionReason = TransferQueueActionRejectionReason.QueueShuttingDown;
                return false;
            }

            foreach (Guid id in distinctIds)
            {
                if (!_drafts.TryGetValue(id, out TransferQueueDraftState? draft))
                {
                    rejectionReason = TransferQueueActionRejectionReason.DraftNotFound;
                    return false;
                }
                if (_tasks.ContainsKey(id))
                {
                    rejectionReason = TransferQueueActionRejectionReason.DraftAlreadyPromoted;
                    return false;
                }
                if (expectedGenerations is not null
                    && (!expectedGenerations.TryGetValue(id, out int generation)
                        || draft.Generation != generation))
                {
                    rejectionReason = TransferQueueActionRejectionReason.DraftGenerationChanged;
                    return false;
                }
            }

            if (stoppedAttempts is not null)
            {
                foreach ((Guid taskId, int expectedAttempt) in stoppedAttempts)
                {
                    if (!_tasks.TryGetValue(taskId, out TransferQueueTaskState? task))
                    {
                        rejectionReason = TransferQueueActionRejectionReason.TaskNotFound;
                        return false;
                    }
                    if (task.Attempt != expectedAttempt)
                    {
                        rejectionReason = TransferQueueActionRejectionReason.AttemptChanged;
                        return false;
                    }
                    if (task.Status != TransferQueueTaskStatus.Stopped)
                    {
                        rejectionReason = TransferQueueActionRejectionReason.TaskNotStopped;
                        return false;
                    }
                    rejectionReason = GetAbortRemainderRejectionReason(task);
                    if (rejectionReason != TransferQueueActionRejectionReason.None)
                    {
                        return false;
                    }
                }
            }

            foreach (Guid id in distinctIds)
            {
                _draftOrder.Remove(id);
                if (!_drafts.Remove(id, out TransferQueueDraftState? draft))
                {
                    continue;
                }
                if (_editingDraftIds.TryGetValue(draft.Kind, out Guid editingId) && editingId == id)
                {
                    _editingDraftIds.Remove(draft.Kind);
                }
            }
            if (stoppedAttempts is not null)
            {
                foreach (Guid id in stoppedAttempts.Keys)
                {
                    TransferQueueTaskState task = _tasks[id];
                    FinalizeStoppedAbortLocked(task);
                }
            }
            return true;
        }
    }

    public bool TryMoveDraft(Guid id, int offset)
    {
        lock (_sync)
        {
            int index = _draftOrder.IndexOf(id);
            int target = index + Math.Sign(offset);
            if (index < 0 || target < 0 || target >= _draftOrder.Count || offset == 0)
            {
                return false;
            }
            _draftOrder.RemoveAt(index);
            _draftOrder.Insert(target, id);
            return true;
        }
    }

    public bool TryPromoteDrafts(
        IReadOnlyList<TransferQueueTaskDefinition> definitions,
        out IReadOnlyList<TransferQueueTaskState> queuedTasks)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        lock (_sync)
        {
            if (_shutdownRequested || definitions.Count == 0
                || definitions.Select(definition => definition.Id).Distinct().Count() != definitions.Count
                || definitions.Any(definition => !_drafts.TryGetValue(definition.Id, out TransferQueueDraftState? draft)
                    || _tasks.ContainsKey(definition.Id)
                    || !DraftMatchesDefinition(draft!, definition)))
            {
                queuedTasks = Array.Empty<TransferQueueTaskState>();
                return false;
            }

            List<TransferQueueTaskState> promoted = new(definitions.Count);
            foreach (TransferQueueTaskDefinition definition in definitions)
            {
                if (_drafts.Remove(definition.Id, out TransferQueueDraftState? draft)
                    && _editingDraftIds.TryGetValue(draft.Kind, out Guid editingId)
                    && editingId == definition.Id)
                {
                    _editingDraftIds.Remove(draft.Kind);
                }
                _draftOrder.Remove(definition.Id);
                TransferQueueTaskState task = new(definition with { OriginKind = TransferQueueTaskOrigin.ManagerRegistration });
                _tasks.Add(definition.Id, task);
                _registeredOrder.Add(definition.Id);
                _pending.Enqueue(new PendingEntry(definition.Id, task.Attempt));
                promoted.Add(task);
            }
            queuedTasks = promoted;
            return true;
        }
    }

    private static void AppendDraftTargetsLocked(TransferQueueDraftState draft, IEnumerable<TransferQueueDraftTarget> targets)
    {
        Dictionary<string, int> existing = draft.Targets
            .Select((target, index) => (target.SourcePath, index))
            .ToDictionary(pair => pair.SourcePath, pair => pair.index, StringComparer.OrdinalIgnoreCase);
        foreach (TransferQueueDraftTarget target in targets)
        {
            string? path = NormalizeDraftPath(target.SourcePath);
            if (path is null)
            {
                continue;
            }
            TransferQueueDraftTarget normalized = target with { SourcePath = path };
            if (existing.TryGetValue(path, out int existingIndex))
            {
                draft.Targets[existingIndex] = MergeDraftTargetOrigins(draft.Targets[existingIndex], normalized);
                continue;
            }
            existing.Add(path, draft.Targets.Count);
            draft.Targets.Add(normalized);
        }
    }

    internal static bool TryNormalizeDraftTargets(
        IEnumerable<TransferQueueDraftTarget> targets,
        out TransferQueueDraftTarget[] normalizedTargets)
    {
        var normalized = new List<TransferQueueDraftTarget>();
        var indexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (TransferQueueDraftTarget target in targets)
        {
            string? path = NormalizeDraftPath(target.SourcePath);
            if (path is null)
            {
                normalizedTargets = Array.Empty<TransferQueueDraftTarget>();
                return false;
            }
            TransferQueueDraftTarget normalizedTarget = target with { SourcePath = path };
            if (indexes.TryGetValue(path, out int existingIndex))
            {
                normalized[existingIndex] = MergeDraftTargetOrigins(normalized[existingIndex], normalizedTarget);
            }
            else
            {
                indexes.Add(path, normalized.Count);
                normalized.Add(normalizedTarget);
            }
        }
        normalizedTargets = normalized.ToArray();
        return true;
    }

    private static TransferQueueDraftTarget MergeDraftTargetOrigins(
        TransferQueueDraftTarget existing,
        TransferQueueDraftTarget incoming)
    {
        TransferQueueDraftTargetOrigin[] origins = existing.AllOrigins()
            .Concat(incoming.AllOrigins())
            .Where(origin => origin.Origin is not null)
            .GroupBy(origin => (origin.Origin!.Value.CategoryId, origin.Origin.Value.TabId))
            .Select(group => new TransferQueueDraftTargetOrigin(
                group.First().Origin,
                group.Any(origin => origin.IsMarked)))
            .ToArray();
        if (origins.Length == 0)
        {
            return existing;
        }
        return existing with
        {
            Origin = origins[0].Origin,
            IsMarked = origins[0].IsMarked,
            AdditionalOrigins = Array.AsReadOnly(origins.Skip(1).ToArray())
        };
    }

    private static bool DraftMatchesDefinition(TransferQueueDraftState draft, TransferQueueTaskDefinition definition)
    {
        string[] draftPaths = draft.Targets.Select(target => target.SourcePath).ToArray();
        if (draft.Kind != definition.Kind
            || draft.RecordDragCopyUndo != definition.RecordDragCopyUndo
            || (!definition.AllowDestinationOverrideForExecution
                && !string.IsNullOrWhiteSpace(draft.DestinationDirectory)
                && !string.Equals(draft.DestinationDirectory, definition.DestinationDirectory, StringComparison.OrdinalIgnoreCase))
            || definition.DraftGeneration != draft.Generation
            || !draftPaths.SequenceEqual(definition.Selection.FullPaths, StringComparer.OrdinalIgnoreCase)
            || definition.OriginTargets is not { } originTargets
            || originTargets.Count != draft.Targets.Count)
        {
            return false;
        }
        for (int index = 0; index < draft.Targets.Count; index++)
        {
            TransferQueueDraftTarget expected = draft.Targets[index];
            TransferQueueDraftTarget actual = originTargets[index];
            if (!string.Equals(expected.SourcePath, actual.SourcePath, StringComparison.OrdinalIgnoreCase)
                || !expected.AllOrigins().Select(OriginIdentity).SequenceEqual(actual.AllOrigins().Select(OriginIdentity)))
            {
                return false;
            }
        }
        return true;

        static (string? CategoryId, Guid? TabId, bool IsMarked, bool IsReadOnly) OriginIdentity(TransferQueueDraftTargetOrigin targetOrigin)
            => (targetOrigin.Origin?.CategoryId, targetOrigin.Origin?.TabId, targetOrigin.IsMarked, targetOrigin.Origin?.IsReadOnly == true);
    }

    private static string? NormalizeDraftPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    public TransferQueueTaskState Enqueue(TransferQueueTaskDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!TryEnqueue(definition, out TransferQueueTaskState? task))
        {
            throw new InvalidOperationException("Transfer queue is shutting down.");
        }
        return task ?? throw new InvalidOperationException("Transfer queue accepted a task without creating state.");
    }

    public bool TryEnqueue(TransferQueueTaskDefinition definition, out TransferQueueTaskState? enqueuedTask)
    {
        ArgumentNullException.ThrowIfNull(definition);
        lock (_sync)
        {
            if (_shutdownRequested)
            {
                enqueuedTask = null;
                return false;
            }
            if (_tasks.ContainsKey(definition.Id))
            {
                throw new InvalidOperationException("Transfer task ID already exists.");
            }

            if (definition.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove
                && _tasks.Values.Any(task => task.Definition.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove
                    && task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running))
            {
                enqueuedTask = null;
                return false;
            }

            TransferQueueTaskState task = new(definition);
            _tasks.Add(definition.Id, task);
            _registeredOrder.Add(definition.Id);
            if (definition.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove)
            {
                PrependPendingLocked(new PendingEntry(definition.Id, task.Attempt));
                TransferQueueTaskState? runningManagerTask = _tasks.Values.FirstOrDefault(candidate =>
                    candidate.Definition.OriginKind == TransferQueueTaskOrigin.ManagerRegistration
                    && candidate.Status == TransferQueueTaskStatus.Running);
                if (runningManagerTask is not null
                    && runningManagerTask.StopReason == TransferQueueStopReason.None
                    && !runningManagerTask.UserStopRequested)
                {
                    runningManagerTask.PriorityInterruptRequested = true;
                    runningManagerTask.AppendExecutionLog(
                        $"{DateTimeOffset.Now:HH:mm:ss} 通常コピー・移動を優先するため、安全境界で一時停止します。{Environment.NewLine}");
                }
            }
            else
            {
                _pending.Enqueue(new PendingEntry(definition.Id, task.Attempt));
            }
            enqueuedTask = task;
            return true;
        }
    }

    private void PrependPendingLocked(PendingEntry entry)
    {
        PendingEntry[] remaining = _pending.ToArray();
        _pending.Clear();
        _pending.Enqueue(entry);
        foreach (PendingEntry pending in remaining)
        {
            _pending.Enqueue(pending);
        }
    }

    private void RetryLocked(TransferQueueTaskState task, bool preserveCompletionCallback, bool prepend)
    {
        task.Status = TransferQueueTaskStatus.Queued;
        task.Phase = TransferQueueProgressPhase.Queued;
        task.CancellationAcceptedAtTimestamp = null;
        task.CancellationEngineStoppedRecorded = false;
        task.CancellationVerificationStarted = false;
        task.CancellationVerificationFinished = false;
        task.CurrentPath = null;
        task.CurrentFileBytes = null;
        task.CurrentFileTotalBytes = null;
        task.CurrentFilePercent = null;
        task.ResultMessage = null;
        task.PresentationResultMessage = null;
        task.CurrentAttemptStartedAt = null;
        task.CurrentAttemptLog.Clear();
        task.UserStopRequested = false;
        task.UserAbortRequested = false;
        task.PriorityInterruptRequested = false;
        task.StopReason = TransferQueueStopReason.None;
        task.Definition = preserveCompletionCallback
            ? task.Definition
            : task.Definition with { CompletionCallback = null };
        task.Attempt++;
        TransferQueueTaskState.RebuildAllByteProgress(task);
        task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} 再試行 {task.Attempt - 1} を登録しました。{Environment.NewLine}", includeInCurrentAttempt: false);
        PendingEntry entry = new(task.Definition.Id, task.Attempt);
        if (prepend)
        {
            PrependPendingLocked(entry);
        }
        else
        {
            _pending.Enqueue(entry);
        }
    }

    /// <summary>
    /// Registers a transfer that is executed by an existing file-operation workflow, not by the
    /// queue runner. It shares the queue's progress/history projection and cancellation identity
    /// without creating a registered draft or changing FIFO order.
    /// </summary>
    public bool TryStartImmediateOperation(
        TransferQueueTaskDefinition definition,
        out TransferQueueTaskState? startedTask,
        out CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        lock (_sync)
        {
            if (_shutdownRequested
                || definition.Id == Guid.Empty
                || _tasks.ContainsKey(definition.Id)
                || _drafts.ContainsKey(definition.Id)
                || definition.Kind is not (FileOperationCommandKind.Copy or FileOperationCommandKind.Move))
            {
                startedTask = null;
                cancellationToken = CancellationToken.None;
                return false;
            }

            TransferQueueTaskDefinition immediateDefinition = definition with
            {
                IsImmediateOperation = true
            };
            TransferQueueTaskState task = new(immediateDefinition)
            {
                Status = TransferQueueTaskStatus.Running,
                Phase = TransferQueueProgressPhase.Preparing,
                CurrentAttemptStartedAt = DateTimeOffset.UtcNow,
                Cancellation = new TransferAttemptCancellation()
            };
            _tasks.Add(immediateDefinition.Id, task);
            _registeredOrder.Add(immediateDefinition.Id);
            startedTask = task;
            cancellationToken = task.Cancellation.Token;
            return true;
        }
    }

    public bool TryStartNext(out TransferQueueTaskState? task)
    {
        lock (_sync)
        {
            if (_shutdownRequested
                || _tasks.Values.Any(item => item.Status == TransferQueueTaskStatus.Stopped
                    && item.StopReason == TransferQueueStopReason.AwaitingDecision))
            {
                task = null;
                return false;
            }
            while (_pending.Count > 0)
            {
                PendingEntry entry = _pending.Dequeue();
                if (!_tasks.TryGetValue(entry.TaskId, out task)
                    || task.Status != TransferQueueTaskStatus.Queued
                    || task.Attempt != entry.Attempt)
                {
                    continue;
                }

                task.Status = TransferQueueTaskStatus.Running;
                task.CurrentAttemptStartedAt = DateTimeOffset.UtcNow;
                task.CurrentAttemptLog.Clear();
                task.ProcessedItems = task.CompletedActionIndexes.Count + task.ExplicitlySkippedActionIndexes.Count;
                task.CurrentPath = null;
                task.ResultMessage = null;
                task.PresentationResultMessage = null;
                task.Phase = TransferQueueProgressPhase.Preparing;
                task.CurrentFileBytes = null;
                task.CurrentFileTotalBytes = null;
                task.CurrentFilePercent = null;
                task.CancellationAcceptedAtTimestamp = null;
                task.CancellationEngineStoppedRecorded = false;
                task.CancellationVerificationStarted = false;
                task.CancellationVerificationFinished = false;
                if (task.Attempt > 1)
                {
                    HashSet<int> completedActionIndexes = task.CompletedActionIndexes;
                    foreach (int actionIndex in task.ActionFileSizes.Keys
                        .Concat(task.ActionFileBytes.Keys)
                        .Concat(task.ActionByteProgressUnknown)
                        .Distinct()
                        .Where(index => !completedActionIndexes.Contains(index))
                        .ToArray())
                    {
                        task.ActionFileSizes.Remove(actionIndex);
                        task.ActionFileManifestComplete.Remove(actionIndex);
                        task.ActionMeasuredFileSizes.Remove(actionIndex);
                        task.ActionFileBytes.Remove(actionIndex);
                        task.ActionByteProgressUnknown.Remove(actionIndex);
                    }
                }
                TransferQueueTaskState.RebuildAllByteProgress(task);
                task.Cancellation = new TransferAttemptCancellation();
                return true;
            }
        }

        task = null;
        return false;
    }

    public bool TryGetCancellation(Guid id, out CancellationToken token)
    {
        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                && task.Status == TransferQueueTaskStatus.Running
                && task.Cancellation is { } cancellation)
            {
                token = cancellation.Token;
                return true;
            }
        }

        token = CancellationToken.None;
        return false;
    }

    public void ReportProgress(Guid id, int processedItems, string? currentPath, int? expectedAttempt = null)
    {
        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                && task.Status == TransferQueueTaskStatus.Running
                && task.Phase != TransferQueueProgressPhase.Canceling
                && (expectedAttempt is null || task.Attempt == expectedAttempt.Value))
            {
                task.ProcessedItems = Math.Max(
                    task.CompletedActionIndexes.Count,
                    Math.Clamp(processedItems, 0, Math.Max(0, task.TotalItems)));
                task.CurrentPath = currentPath;
            }
        }
    }

    public void ReportActionFileManifest(
        Guid id,
        int attempt,
        int actionIndex,
        IReadOnlyDictionary<string, long> fileSizes)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Status != TransferQueueTaskStatus.Running
                || task.Phase == TransferQueueProgressPhase.Canceling
                || task.Attempt != attempt
                || actionIndex < 0
                || actionIndex >= task.TotalItems
                || task.CompletedActionIndexes.Contains(actionIndex))
            {
                return;
            }

            var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach ((string path, long size) in fileSizes)
            {
                if (size >= 0)
                {
                    sizes[TransferQueueTaskState.NormalizeProgressPath(path)] = size;
                }
            }
            task.ActionFileSizes[actionIndex] = sizes;
            task.ActionFileManifestComplete.Add(actionIndex);
            if (task.ActionMeasuredFileSizes.TryGetValue(actionIndex, out Dictionary<string, long>? measuredSizes))
            {
                foreach ((string path, long size) in measuredSizes)
                {
                    sizes[path] = size;
                }
            }
            task.ActionByteProgressUnknown.Remove(actionIndex);
            if (task.ActionFileBytes.TryGetValue(actionIndex, out Dictionary<string, long>? progress))
            {
                foreach (string path in progress.Keys.Where(path => !sizes.ContainsKey(path)).ToArray())
                {
                    progress.Remove(path);
                }
                foreach ((string path, long transferred) in progress.ToArray())
                {
                    progress[path] = Math.Clamp(transferred, 0, sizes[path]);
                }
            }
            TransferQueueTaskState.RebuildActionByteProgress(task, actionIndex);
        }
    }

    public void ClearActionFileManifest(Guid id, int attempt, int actionIndex)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Status != TransferQueueTaskStatus.Running
                || task.Phase == TransferQueueProgressPhase.Canceling
                || task.Attempt != attempt
                || actionIndex < 0
                || actionIndex >= task.TotalItems
                || task.CompletedActionIndexes.Contains(actionIndex))
            {
                return;
            }

            task.ActionFileSizes.Remove(actionIndex);
            task.ActionFileManifestComplete.Remove(actionIndex);
            task.ActionMeasuredFileSizes.Remove(actionIndex);
            task.ActionFileBytes.Remove(actionIndex);
            task.ActionByteProgressUnknown.Remove(actionIndex);
            TransferQueueTaskState.RebuildActionByteProgress(task, actionIndex, 0, 0);
        }
    }

    public void MarkActionByteProgressUnknown(Guid id, int attempt, int actionIndex)
    {
        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                && task.Status == TransferQueueTaskStatus.Running
                && task.Phase != TransferQueueProgressPhase.Canceling
                && task.Attempt == attempt
                && actionIndex >= 0
                && actionIndex < task.TotalItems
                && !task.CompletedActionIndexes.Contains(actionIndex))
            {
                task.ActionByteProgressUnknown.Add(actionIndex);
                TransferQueueTaskState.RebuildActionByteProgress(task, actionIndex);
            }
        }
    }

    public void ReportFileBytes(Guid id, int attempt, int actionIndex, string path, long transferred, long total)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Status != TransferQueueTaskStatus.Running
                || task.Phase == TransferQueueProgressPhase.Canceling
                || task.Attempt != attempt
                || actionIndex < 0
                || actionIndex >= task.TotalItems
                || task.CompletedActionIndexes.Contains(actionIndex))
            {
                return;
            }

            task.CurrentPath = path;
            task.Phase = TransferQueueProgressPhase.Copying;
            string normalizedPath = TransferQueueTaskState.NormalizeProgressPath(path);
            if (!task.ActionFileSizes.TryGetValue(actionIndex, out Dictionary<string, long>? sizes))
            {
                sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                task.ActionFileSizes[actionIndex] = sizes;
            }
            bool hadOldSize = sizes.TryGetValue(normalizedPath, out long oldSize);
            long newTotal = Math.Max(0, total);
            sizes[normalizedPath] = newTotal;
            if (!task.ActionMeasuredFileSizes.TryGetValue(actionIndex, out Dictionary<string, long>? measuredSizes))
            {
                measuredSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                task.ActionMeasuredFileSizes[actionIndex] = measuredSizes;
            }
            measuredSizes[normalizedPath] = newTotal;
            if (!task.ActionFileBytes.TryGetValue(actionIndex, out Dictionary<string, long>? fileProgress))
            {
                fileProgress = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                task.ActionFileBytes[actionIndex] = fileProgress;
            }
            long oldClampedProgress = hadOldSize && fileProgress.TryGetValue(normalizedPath, out long oldTransferred)
                ? Math.Clamp(oldTransferred, 0, oldSize)
                : 0;
            long boundedTransferred = Math.Clamp(transferred, 0, newTotal);
            fileProgress[normalizedPath] = boundedTransferred;
            task.CurrentFileBytes = boundedTransferred;
            task.CurrentFileTotalBytes = newTotal;
            task.CurrentFilePercent = total > 0
                ? (int)Math.Clamp((double)boundedTransferred * 100d / total, 0d, 100d)
                : 100;
            TransferQueueTaskState.ApplyFileProgressDelta(
                task,
                actionIndex,
                hadOldSize ? oldSize : 0,
                newTotal,
                oldClampedProgress,
                boundedTransferred);
        }
    }

    public void ReportFilePercent(Guid id, int attempt, int actionIndex, string path, int percent)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Status != TransferQueueTaskStatus.Running
                || task.Phase == TransferQueueProgressPhase.Canceling
                || task.Attempt != attempt
                || actionIndex < 0
                || actionIndex >= task.TotalItems
                || task.CompletedActionIndexes.Contains(actionIndex))
            {
                return;
            }

            task.CurrentPath = path;
            task.Phase = TransferQueueProgressPhase.Copying;
            int boundedPercent = Math.Clamp(percent, 0, 100);
            string normalizedPath = TransferQueueTaskState.NormalizeProgressPath(path);
            bool updatedProgress = false;
            long oldClampedProgress = 0;
            long newTransferred = 0;
            if (task.ActionFileSizes.TryGetValue(actionIndex, out Dictionary<string, long>? sizes)
                && sizes.TryGetValue(normalizedPath, out long total))
            {
                newTransferred = total == 0
                    ? 0
                    : (long)Math.Clamp(Math.Floor((double)total * boundedPercent / 100d), 0d, total);
                if (!task.ActionFileBytes.TryGetValue(actionIndex, out Dictionary<string, long>? progress))
                {
                    progress = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                    task.ActionFileBytes[actionIndex] = progress;
                }
                oldClampedProgress = progress.TryGetValue(normalizedPath, out long oldTransferred)
                    ? Math.Clamp(oldTransferred, 0, total)
                    : 0;
                progress[normalizedPath] = newTransferred;
                task.CurrentFileBytes = newTransferred;
                task.CurrentFileTotalBytes = total;
                updatedProgress = true;
            }
            else
            {
                task.CurrentFileBytes = null;
                task.CurrentFileTotalBytes = null;
            }
            task.CurrentFilePercent = boundedPercent;
            if (updatedProgress)
            {
                TransferQueueTaskState.ApplyFileProgressDelta(
                    task,
                    actionIndex,
                    oldFileSize: 0,
                    newFileSize: 0,
                    oldClampedProgress,
                    newTransferred);
            }
        }
    }

    public void SetProgressPhase(Guid id, int attempt, TransferQueueProgressPhase phase, string? currentPath = null)
    {
        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                && task.Status == TransferQueueTaskStatus.Running
                && task.Attempt == attempt)
            {
                if (task.Phase == TransferQueueProgressPhase.Canceling)
                {
                    if ((phase is TransferQueueProgressPhase.Verifying
                            or TransferQueueProgressPhase.Finalizing
                            or TransferQueueProgressPhase.FinalizingMove)
                        && !task.CancellationVerificationStarted)
                    {
                        task.CancellationEngineStoppedRecorded = true;
                        task.CancellationVerificationStarted = true;
                        long elapsed = CancellationElapsedMilliseconds(task);
                        task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T3 転送engine停止確認 / attempt={attempt} / T1から{elapsed} ms{Environment.NewLine}");
                        task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T4 照合・後処理開始 / attempt={attempt} / T1から{elapsed} ms{Environment.NewLine}");
                    }
                    return;
                }
                task.Phase = phase;
                if (currentPath is not null)
                {
                    task.CurrentPath = currentPath;
                }
                if (phase != TransferQueueProgressPhase.Copying)
                {
                    task.CurrentFileBytes = null;
                    task.CurrentFileTotalBytes = null;
                    task.CurrentFilePercent = null;
                }
            }
        }
    }

    public void ReportActionCompleted(Guid id, int attempt, int actionIndex)
    {
        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                && task.Status == TransferQueueTaskStatus.Running
                && task.Attempt == attempt
                && actionIndex >= 0
                && actionIndex < task.TotalItems)
            {
                task.CompletedActionIndexes.Add(actionIndex);
                task.ActionByteProgressUnknown.Remove(actionIndex);
                task.MoveFinalizationEvidence.Remove(actionIndex);
                task.ProcessedItems = task.CompletedActionIndexes.Count;
                task.CurrentPath = null;
                task.CurrentFileBytes = null;
                task.CurrentFileTotalBytes = null;
                task.CurrentFilePercent = null;
                TransferQueueTaskState.RebuildActionByteProgress(task, actionIndex);
            }
        }
    }

    public bool ReportActionSkipped(Guid id, int attempt, int actionIndex, string reason)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Status != TransferQueueTaskStatus.Running
                || task.Attempt != attempt
                || actionIndex < 0
                || actionIndex >= task.TotalItems
                || task.CompletedActionIndexes.Contains(actionIndex))
            {
                return false;
            }

            task.ExplicitlySkippedActionIndexes.Add(actionIndex);
            task.ActionFileSizes.Remove(actionIndex);
            task.ActionFileBytes.Remove(actionIndex);
            task.ActionByteProgressUnknown.Remove(actionIndex);
            task.ProcessedItems = task.CompletedActionIndexes.Count + task.ExplicitlySkippedActionIndexes.Count;
            task.CurrentPath = null;
            task.CurrentFileBytes = null;
            task.CurrentFileTotalBytes = null;
            task.CurrentFilePercent = null;
            task.ResultMessage = "一部項目をスキップしました。";
            task.PresentationResultMessage = UiText.Get("application.transfer_queue.partial_items_skipped");
            TransferQueueTaskState.RebuildActionByteProgress(task, actionIndex, 0, 0);
            task.AppendAttemptLog(attempt, $"明示スキップ: action={actionIndex} / {reason}");
            return true;
        }
    }

    public void AppendLog(Guid id, string message, int? expectedAttempt = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                && (expectedAttempt is null
                    || (task.Attempt == expectedAttempt.Value && task.Status == TransferQueueTaskStatus.Running)))
            {
                string line = $"{DateTimeOffset.Now:HH:mm:ss} {message}{Environment.NewLine}";
                task.AppendExecutionLog(line);
            }
        }
    }

    public IReadOnlySet<int> GetCompletedActionIndexes(Guid id)
    {
        lock (_sync)
        {
            return _tasks.TryGetValue(id, out TransferQueueTaskState? task)
                ? new HashSet<int>(task.CompletedActionIndexes)
                : new HashSet<int>();
        }
    }

    public IReadOnlySet<int> GetExplicitlySkippedActionIndexes(Guid id)
    {
        lock (_sync)
        {
            return _tasks.TryGetValue(id, out TransferQueueTaskState? task)
                ? new HashSet<int>(task.ExplicitlySkippedActionIndexes)
                : new HashSet<int>();
        }
    }

    public bool ReportMoveCheckpoint(Guid id, int actionIndex, int attempt, TransferMoveCheckpoint checkpoint)
    {
        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                && task.Status == TransferQueueTaskStatus.Running
                && task.Attempt == attempt
                && actionIndex >= 0
                && actionIndex < task.TotalItems
                && !task.CompletedActionIndexes.Contains(actionIndex)
                && string.Equals(task.Definition.Actions[actionIndex].SourcePath, checkpoint.SourcePath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(task.Definition.Actions[actionIndex].DestinationPath, checkpoint.DestinationPath, StringComparison.OrdinalIgnoreCase)
                && task.Definition.Actions[actionIndex].IsDirectory == checkpoint.IsDirectory)
            {
                if (task.MoveFinalizationEvidence.TryGetValue(actionIndex, out TransferMoveFinalizationEvidence? current))
                {
                    if (current.TaskId != id
                        || current.ActionIndex != actionIndex
                        || attempt < current.FinalizedAttempt
                        || !string.Equals(current.Checkpoint.SourcePath, checkpoint.SourcePath, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(current.Checkpoint.DestinationPath, checkpoint.DestinationPath, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    TransferMoveCheckpoint merged = MergeMoveCheckpointItems(current.Checkpoint, checkpoint);
                    task.MoveFinalizationEvidence[actionIndex] = current with
                    {
                        FinalizedAttempt = attempt,
                        Checkpoint = TransferCheckpointSnapshot.Freeze(merged)
                    };
                    return true;
                }

                task.MoveFinalizationEvidence[actionIndex] = new TransferMoveFinalizationEvidence(
                    id,
                    actionIndex,
                    attempt,
                    TransferCheckpointSnapshot.IsFrozen(checkpoint)
                        ? checkpoint
                        : TransferCheckpointSnapshot.Freeze(checkpoint));
                return true;
            }

            return false;
        }
    }

    internal bool RemoveCreatedDestinationDirectoryCheckpoint(
        Guid id,
        int actionIndex,
        int attempt,
        string sourcePath,
        string destinationPath,
        FileOperationDirectoryIdentity expectedDestinationIdentity)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Status != TransferQueueTaskStatus.Running
                || task.Attempt != attempt
                || !task.MoveFinalizationEvidence.TryGetValue(actionIndex, out TransferMoveFinalizationEvidence? evidence)
                || evidence.TaskId != id
                || evidence.ActionIndex != actionIndex
                || evidence.FinalizedAttempt != attempt
                || evidence.Checkpoint.ItemCheckpoints is not { } currentItems)
            {
                return false;
            }

            string sourceKey = Path.GetFullPath(sourcePath);
            if (!currentItems.TryGetValue(sourceKey, out TransferActionItemCheckpoint? item)
                || !item.CreatedDestinationDirectory
                || item.State != TransferItemExecutionState.DestinationCommitted
                || !string.Equals(Path.GetFullPath(item.DestinationPath), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase)
                || item.DestinationIdentity is not { } destinationIdentity
                || destinationIdentity.VolumeSerialNumber != expectedDestinationIdentity.VolumeSerialNumber
                || destinationIdentity.FileIndex != expectedDestinationIdentity.FileIndex
                || destinationIdentity.CreationUtcTicks != expectedDestinationIdentity.CreationUtcTicks)
            {
                return false;
            }

            var nextItems = currentItems.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
            nextItems.Remove(sourceKey);
            if (nextItems.Count == 0)
            {
                task.MoveFinalizationEvidence.Remove(actionIndex);
                return true;
            }
            TransferMoveCheckpoint nextCheckpoint = TransferCheckpointSnapshot.Freeze(
                evidence.Checkpoint with { ItemCheckpoints = nextItems });
            task.MoveFinalizationEvidence[actionIndex] = evidence with
            {
                FinalizedAttempt = attempt,
                Checkpoint = nextCheckpoint
            };
            return true;
        }
    }

    public IReadOnlyDictionary<int, TransferMoveFinalizationEvidence> GetMoveFinalizationEvidence(Guid id)
    {
        lock (_sync)
        {
            return _tasks.TryGetValue(id, out TransferQueueTaskState? task)
                ? task.MoveFinalizationEvidence.ToDictionary(pair => pair.Key, pair => pair.Value)
                : new Dictionary<int, TransferMoveFinalizationEvidence>();
        }
    }

    public void SetMergeCleanupPending(Guid id, int attempt, bool pending)
    {
        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                && task.Status == TransferQueueTaskStatus.Running && task.Attempt == attempt)
            {
                task.MergeCleanupPending = pending;
            }
        }
    }

    internal bool IsMergeCleanupPending(Guid id)
    {
        lock (_sync)
        {
            return _tasks.TryGetValue(id, out TransferQueueTaskState? task) && task.MergeCleanupPending;
        }
    }

    public IReadOnlySet<string> GetPreparedLinkSources(Guid id)
    {
        lock (_sync)
        {
            var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task))
            {
                foreach (TransferMoveFinalizationEvidence evidence in task.MoveFinalizationEvidence.Values)
                {
                    if (evidence.Checkpoint.ItemCheckpoints is null) continue;
                    foreach (TransferActionItemCheckpoint item in evidence.Checkpoint.ItemCheckpoints.Values)
                    {
                        if (item.IsReparsePoint
                            && item.State is TransferItemExecutionState.Completed or TransferItemExecutionState.DestinationCommitted)
                        {
                            sources.Add(Path.GetFullPath(item.SourcePath));
                        }
                    }
                }
            }
            return sources;
        }
    }

    private static TransferMoveCheckpoint MergeMoveCheckpointItems(
        TransferMoveCheckpoint previous,
        TransferMoveCheckpoint incoming)
    {
        var mergedItems = new Dictionary<string, TransferActionItemCheckpoint>(StringComparer.OrdinalIgnoreCase);
        if (previous.ItemCheckpoints is not null)
        {
            foreach ((string key, TransferActionItemCheckpoint item) in previous.ItemCheckpoints)
                mergedItems[key] = item;
        }
        if (incoming.ItemCheckpoints is not null)
        {
            foreach ((string key, TransferActionItemCheckpoint incomingItem) in incoming.ItemCheckpoints)
            {
                if (!mergedItems.TryGetValue(key, out TransferActionItemCheckpoint? previousItem))
                {
                    mergedItems[key] = incomingItem;
                    continue;
                }

                bool terminalPrevious = previousItem.State is TransferItemExecutionState.Completed or TransferItemExecutionState.Skipped;
                bool incomingWouldRegress = incomingItem.State == TransferItemExecutionState.NotCompleted
                    && previousItem.State is TransferItemExecutionState.DestinationCommitted or TransferItemExecutionState.Uncertain;
                if (terminalPrevious || incomingWouldRegress)
                {
                    mergedItems[key] = previousItem with
                    {
                        CreatedDestinationDirectory = previousItem.CreatedDestinationDirectory || incomingItem.CreatedDestinationDirectory,
                        RemovedSourceDirectory = previousItem.RemovedSourceDirectory || incomingItem.RemovedSourceDirectory
                    };
                    continue;
                }

                mergedItems[key] = incomingItem with
                {
                    CreatedDestinationDirectory = previousItem.CreatedDestinationDirectory || incomingItem.CreatedDestinationDirectory,
                    RemovedSourceDirectory = previousItem.RemovedSourceDirectory || incomingItem.RemovedSourceDirectory,
                    TransferredBytes = Math.Max(previousItem.TransferredBytes, incomingItem.TransferredBytes)
                };
            }
        }

        return incoming with
        {
            ItemCheckpoints = previous.ItemCheckpoints is null && incoming.ItemCheckpoints is null
                ? null
                : mergedItems
        };
    }

    public bool TryReplaceDefinition(Guid id, int attempt, TransferQueueTaskDefinition definition)
    {
        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                && task.Status == TransferQueueTaskStatus.Running)
            {
                if (task.Attempt != attempt
                    || task.Phase == TransferQueueProgressPhase.Canceling
                    || task.Cancellation?.IsCancellationRequested == true)
                {
                    return false;
                }
                task.Definition = definition;
                TransferQueueTaskState.RebuildAllByteProgress(task);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Atomically replaces one running action and clears progress derived from the old plan.
    /// A changed destination cannot discard a checkpoint that already records a filesystem
    /// mutation; callers must keep the old plan and ask the user to resolve that state instead.
    /// </summary>
    public bool TryReplanAction(
        Guid id,
        int attempt,
        int actionIndex,
        TransferPlanAction replannedAction,
        out bool checkpointDiscarded)
    {
        checkpointDiscarded = false;
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Status != TransferQueueTaskStatus.Running
                || task.Attempt != attempt
                || task.Phase == TransferQueueProgressPhase.Canceling
                || task.Cancellation?.IsCancellationRequested == true
                || actionIndex < 0
                || actionIndex >= task.TotalItems
                || task.CompletedActionIndexes.Contains(actionIndex))
            {
                return false;
            }

            TransferPlanAction previous = task.Definition.Actions[actionIndex];
            if (!string.Equals(previous.SourcePath, replannedAction.SourcePath, StringComparison.OrdinalIgnoreCase)
                || previous.IsDirectory != replannedAction.IsDirectory
                || previous.IsDirectoryMergeRoot != replannedAction.IsDirectoryMergeRoot)
            {
                return false;
            }

            bool checkpointIdentityChanged = !string.Equals(previous.SourcePath, replannedAction.SourcePath, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(previous.DestinationPath, replannedAction.DestinationPath, StringComparison.OrdinalIgnoreCase)
                || previous.IsDirectory != replannedAction.IsDirectory;
            if (checkpointIdentityChanged
                && task.MoveFinalizationEvidence.TryGetValue(actionIndex, out TransferMoveFinalizationEvidence? evidence))
            {
                if (CheckpointMayContainCommittedMutation(evidence.Checkpoint))
                {
                    return false;
                }

                task.MoveFinalizationEvidence.Remove(actionIndex);
                checkpointDiscarded = true;
            }

            TransferPlanAction[] actions = task.Definition.Actions.ToArray();
            actions[actionIndex] = replannedAction;
            task.Definition = task.Definition with { Actions = Array.AsReadOnly(actions) };

            task.ActionFileSizes.Remove(actionIndex);
            task.ActionFileManifestComplete.Remove(actionIndex);
            task.ActionMeasuredFileSizes.Remove(actionIndex);
            task.ActionFileBytes.Remove(actionIndex);
            task.ActionByteProgressUnknown.Remove(actionIndex);
            task.CurrentPath = null;
            task.CurrentFileBytes = null;
            task.CurrentFileTotalBytes = null;
            task.CurrentFilePercent = null;
            TransferQueueTaskState.RebuildActionByteProgress(task, actionIndex, 0, 0);
            return true;
        }
    }

    private static bool CheckpointMayContainCommittedMutation(TransferMoveCheckpoint checkpoint)
    {
        if (checkpoint.ItemCheckpoints is null)
        {
            return true;
        }

        return checkpoint.ItemCheckpoints.Values.Any(item =>
            item.State is TransferItemExecutionState.Completed
                or TransferItemExecutionState.DestinationCommitted
                or TransferItemExecutionState.Uncertain
            || item.WasOverwritten
            || item.CreatedDestinationDirectory
            || item.RemovedSourceDirectory);
    }

    public void Complete(Guid id, FileOperationResult result, string? message = null, string? presentationMessage = null)
    {
        TransferAttemptCancellation? completedCancellation = null;
        int completedAttempt = 0;
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Status != TransferQueueTaskStatus.Running)
            {
                return;
            }

            int accountedItems = task.CompletedActionIndexes.Count + task.ExplicitlySkippedActionIndexes.Count;
            bool planningWasInterrupted = !task.Definition.IsImmediateOperation
                && task.TotalItems == 0 && task.Definition.Selection.Count > 0;
            bool abortRequested = !_shutdownRequested
                && task.UserStopRequested
                && task.UserAbortRequested
                && task.Definition.CanRetry
                && result.ExitStatus == FileOpExitStatus.Canceled;
            bool abortCanBeFinalized = abortRequested && CanSafelyDiscardAbortRemainder(task);
            bool stopped = !_shutdownRequested && task.UserStopRequested && task.Definition.CanRetry
                && result.ExitStatus == FileOpExitStatus.Canceled
                && (accountedItems < task.TotalItems || planningWasInterrupted || task.MergeCleanupPending)
                && !abortCanBeFinalized;
            task.Status = stopped ? TransferQueueTaskStatus.Stopped : result.ExitStatus switch
            {
                FileOpExitStatus.Success => TransferQueueTaskStatus.Succeeded,
                FileOpExitStatus.PartialSuccess => TransferQueueTaskStatus.Partial,
                FileOpExitStatus.Canceled => TransferQueueTaskStatus.Canceled,
                FileOpExitStatus.Skipped => TransferQueueTaskStatus.Skipped,
                _ => TransferQueueTaskStatus.Failed
            };
            task.ProcessedItems = Math.Max(
                task.CompletedActionIndexes.Count + task.ExplicitlySkippedActionIndexes.Count,
                Math.Clamp(result.ProcessedCount, 0, Math.Max(0, task.TotalItems)));
            task.CurrentPath = null;
            task.ResultMessage = message ?? result.CustomMessage;
            task.PresentationResultMessage = presentationMessage;
            task.Phase = stopped ? TransferQueueProgressPhase.Stopped : result.ExitStatus == FileOpExitStatus.Canceled
                ? TransferQueueProgressPhase.Canceled
                : TransferQueueProgressPhase.Completed;
            task.CurrentFileBytes = null;
            task.CurrentFileTotalBytes = null;
            task.CurrentFilePercent = null;
            if (stopped)
            {
                task.ProcessedItems = accountedItems;
                if (!string.IsNullOrWhiteSpace(task.ResultMessage))
                {
                    task.AppendExecutionLog($"{task.ResultMessage}{Environment.NewLine}");
                }
                task.ResultMessage = planningWasInterrupted
                    ? "転送準備中に停止しました。再開時に元の対象で準備します。"
                    : $"停止中: 成功 {task.CompletedActionIndexes.Count}/{task.TotalItems} 件、残り {task.TotalItems - accountedItems} 件"
                        + (task.MergeCleanupPending ? "。移動元の整理が残っています。" : string.Empty)
                        + (abortRequested && !abortCanBeFinalized
                            ? "。中止時に安全を確認できない残作業を保持しています。"
                            : string.Empty);
                task.PresentationResultMessage = planningWasInterrupted
                    ? UiText.Get("application.transfer_queue.stopped_during_planning")
                    : UiText.Format(
                        "application.transfer_queue.stopped_summary",
                        task.CompletedActionIndexes.Count,
                        task.TotalItems,
                        task.TotalItems - accountedItems,
                        (task.MergeCleanupPending ? UiText.Get("application.transfer_queue.stopped_cleanup_pending") : string.Empty)
                            + (abortRequested && !abortCanBeFinalized
                                ? UiText.Get("application.transfer_queue.stopped_abort_remainder_retained")
                                : string.Empty));
                foreach (int actionIndex in task.ActionFileBytes.Keys.ToArray())
                {
                    if (!task.CompletedActionIndexes.Contains(actionIndex))
                    {
                        task.ActionFileBytes.Remove(actionIndex);
                    }
                }
                TransferQueueTaskState.RebuildAllByteProgress(task);
            }
            else if (abortCanBeFinalized)
            {
                task.ProcessedItems = accountedItems;
                task.Definition = task.Definition with { CanRetry = false };
                task.ResultMessage = "中止しました。安全に破棄できる残作業を終了しました。";
                task.PresentationResultMessage = UiText.Get("application.transfer_queue.aborted_safe_remainder");
                task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} {task.ResultMessage}{Environment.NewLine}");
                TransferQueueTaskState.RebuildAllByteProgress(task);
            }
            completedAttempt = task.Attempt;
            completedCancellation = task.Cancellation;
            task.Cancellation = null;
            if (!string.IsNullOrWhiteSpace(task.ResultMessage))
            {
                string line = $"{DateTimeOffset.Now:HH:mm:ss} {task.ResultMessage}{Environment.NewLine}";
                task.AppendExecutionLog(line);
            }
            if (completedCancellation?.IsAccepted == true)
            {
                if (!task.CancellationEngineStoppedRecorded)
                {
                    task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T3 停止境界未確認 / attempt={completedAttempt} / T1から{CancellationElapsedMilliseconds(task)} ms / {task.ResultMessage ?? "終了前に停止確認なし"}{Environment.NewLine}");
                }
                else if (!task.CancellationVerificationStarted)
                {
                    task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T4 照合・後処理未到達 / attempt={completedAttempt} / T1から{CancellationElapsedMilliseconds(task)} ms{Environment.NewLine}");
                }
                else if (!task.CancellationVerificationFinished)
                {
                    task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T4 照合・後処理終了未確認 / attempt={completedAttempt} / T1から{CancellationElapsedMilliseconds(task)} ms{Environment.NewLine}");
                }
            }
            DateTimeOffset completedAt = DateTimeOffset.UtcNow;
            string cancellationElapsed = completedCancellation?.IsAccepted == true
                ? $" / T1から{CancellationElapsedMilliseconds(task)} ms"
                : string.Empty;
            task.AppendExecutionLog($"{completedAt.ToLocalTime():HH:mm:ss.fff} T5 {(stopped ? "停止試行確定" : "終端結果確定")} / attempt={completedAttempt} / {task.Status} / {task.ProcessedItems}/{task.TotalItems}{cancellationElapsed}{Environment.NewLine}");
            task.FinalizeAttempt(completedAt);
            if (task.Definition.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove
                && !stopped
                && task.Status is TransferQueueTaskStatus.Succeeded or TransferQueueTaskStatus.Partial
                    or TransferQueueTaskStatus.Failed or TransferQueueTaskStatus.Canceled or TransferQueueTaskStatus.Skipped)
            {
                ResumePriorityInterruptedManagerTaskLocked();
            }
        }
        completedCancellation?.Dispose();
    }

    private void ResumePriorityInterruptedManagerTaskLocked()
    {
        TransferQueueTaskState? interrupted = _registeredOrder
            .Select(id => _tasks[id])
            .FirstOrDefault(task => task.Definition.OriginKind == TransferQueueTaskOrigin.ManagerRegistration
                && task.Status == TransferQueueTaskStatus.Stopped
                && task.StopReason == TransferQueueStopReason.PriorityInterrupt
                && task.Definition.CanRetry);
        if (interrupted is not null
            && !_tasks.Values.Any(task => task.Definition.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove
                && task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running))
        {
            RetryLocked(interrupted, preserveCompletionCallback: true, prepend: true);
        }
    }

    public Task? TryAcceptPriorityInterruptionAtBoundary(Guid id, int attempt)
    {
        TransferAttemptCancellation? cancellation = null;
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Definition.OriginKind != TransferQueueTaskOrigin.ManagerRegistration
                || task.Status != TransferQueueTaskStatus.Running
                || task.Attempt != attempt
                || !task.PriorityInterruptRequested
                || task.StopReason != TransferQueueStopReason.None
                || task.UserStopRequested
                || task.Cancellation is not { } activeCancellation)
            {
                return null;
            }

            int accountedItems = task.CompletedActionIndexes.Count + task.ExplicitlySkippedActionIndexes.Count;
            if (accountedItems >= task.TotalItems)
            {
                task.PriorityInterruptRequested = false;
                return null;
            }
            if (!activeCancellation.TryAccept())
            {
                return null;
            }

            task.StopReason = TransferQueueStopReason.PriorityInterrupt;
            task.UserStopRequested = true;
            task.UserAbortRequested = false;
            task.Phase = TransferQueueProgressPhase.Canceling;
            task.CancellationAcceptedAtTimestamp = Stopwatch.GetTimestamp();
            task.CancellationEngineStoppedRecorded = false;
            task.CancellationVerificationStarted = false;
            task.CancellationVerificationFinished = false;
            task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} 通常コピー・移動の優先割込みを安全境界で受付 / attempt={attempt}{Environment.NewLine}");
            cancellation = activeCancellation;
        }

        RecordCancellationMilestone(id, attempt, "T2 優先割込みsignal開始");
        return cancellation.StartAcceptedSignal();
    }

    public bool TryTakeCompletionCallback(Guid id, int attempt, out Action? callback)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Attempt != attempt
                || task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running
                || (task.Status == TransferQueueTaskStatus.Stopped
                    && task.StopReason != TransferQueueStopReason.ExplicitUser)
                || task.CompletionCallbackInvoked)
            {
                callback = null;
                return false;
            }

            task.CompletionCallbackInvoked = true;
            callback = task.Definition.CompletionCallback;
            return true;
        }
    }

    public bool Cancel(
        Guid id,
        out Action? completedWhileQueued,
        int? expectedAttempt = null,
        bool requiresStopDecision = false)
    {
        completedWhileQueued = null;
        long requestedAt = Stopwatch.GetTimestamp();
        TransferAttemptCancellation? cancellationToSignal = null;
        int attemptToSignal = 0;
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task))
            {
                return false;
            }
            if (expectedAttempt is { } requestedAttempt && task.Attempt != requestedAttempt)
            {
                return false;
            }

            if (task.Status == TransferQueueTaskStatus.Queued)
            {
                task.Status = TransferQueueTaskStatus.Canceled;
                task.Phase = TransferQueueProgressPhase.Canceled;
                task.ResultMessage = "キュー内で中断されました。";
                task.PresentationResultMessage = UiText.Get("application.transfer_queue.queued_interrupted");
                task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} キュー内で中断されました。{Environment.NewLine}");
                task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T0 中断受付 / T1 待機taskを中断確定 / attempt={task.Attempt}{Environment.NewLine}");
                DateTimeOffset completedAt = DateTimeOffset.UtcNow;
                task.AppendExecutionLog($"{completedAt.ToLocalTime():HH:mm:ss.fff} T5 終端結果確定 / attempt={task.Attempt} / {task.Status} / {task.ProcessedItems}/{task.TotalItems}{Environment.NewLine}");
                task.FinalizeAttempt(completedAt);
                completedWhileQueued = task.Definition.CompletionCallback;
                task.CompletionCallbackInvoked = true;
                if (task.Definition.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove)
                {
                    ResumePriorityInterruptedManagerTaskLocked();
                }
                return true;
            }

            if (task.Status != TransferQueueTaskStatus.Running || task.Cancellation is not { } cancellation)
            {
                return false;
            }

            if (!cancellation.TryAccept())
            {
                if (task.StopReason != TransferQueueStopReason.PriorityInterrupt || !cancellation.IsAccepted)
                {
                    return false;
                }
            }

            task.UserStopRequested = true;
            task.UserAbortRequested = false;
            task.PriorityInterruptRequested = false;
            task.StopReason = requiresStopDecision
                ? TransferQueueStopReason.AwaitingDecision
                : TransferQueueStopReason.ExplicitUser;
            cancellationToSignal = cancellation;
            attemptToSignal = task.Attempt;
            task.Phase = TransferQueueProgressPhase.Canceling;
            task.CancellationAcceptedAtTimestamp = Stopwatch.GetTimestamp();
            task.CancellationEngineStoppedRecorded = false;
            task.CancellationVerificationStarted = false;
            task.CancellationVerificationFinished = false;
            task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T0 利用者の中断操作 / T1 キュー取消を受付・確定 / attempt={task.Attempt} / T0→T1 {Stopwatch.GetElapsedTime(requestedAt).TotalMilliseconds:F1} ms{Environment.NewLine}");
        }

        StartCancellationSignal(id, attemptToSignal, cancellationToSignal!);
        return true;
    }

    public bool Abort(Guid id, int expectedAttempt)
        => Abort(id, expectedAttempt, out _);

    public bool Abort(Guid id, int expectedAttempt, out TransferQueueActionRejectionReason rejectionReason)
    {
        rejectionReason = TransferQueueActionRejectionReason.None;
        lock (_sync)
        {
            if (_shutdownRequested)
            {
                rejectionReason = TransferQueueActionRejectionReason.QueueShuttingDown;
                return false;
            }
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task))
            {
                rejectionReason = TransferQueueActionRejectionReason.TaskNotFound;
                return false;
            }
            if (task.Attempt != expectedAttempt)
            {
                rejectionReason = TransferQueueActionRejectionReason.AttemptChanged;
                return false;
            }
            if (task.Status != TransferQueueTaskStatus.Stopped)
            {
                rejectionReason = TransferQueueActionRejectionReason.TaskNotStopped;
                return false;
            }

            rejectionReason = GetAbortRemainderRejectionReason(task);
            if (rejectionReason != TransferQueueActionRejectionReason.None)
            {
                return false;
            }

            FinalizeStoppedAbortLocked(task);
            if (task.Definition.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove)
            {
                ResumePriorityInterruptedManagerTaskLocked();
            }
            return true;
        }
    }

    public bool ResolveStopDecisionAfterRejectedChoice(Guid id, int expectedAttempt)
    {
        lock (_sync)
        {
            if (_shutdownRequested
                || !_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Attempt != expectedAttempt
                || task.Status != TransferQueueTaskStatus.Stopped
                || task.StopReason != TransferQueueStopReason.AwaitingDecision)
            {
                return false;
            }

            task.StopReason = TransferQueueStopReason.ExplicitUser;
            task.AppendExecutionLog(
                $"{DateTimeOffset.Now:HH:mm:ss.fff} 停止後の選択を安全に適用できなかったため、停止状態で保持しました。後続taskは実行可能です。 / attempt={expectedAttempt}{Environment.NewLine}",
                includeInCurrentAttempt: false);
            return true;
        }
    }

    private static void FinalizeStoppedAbortLocked(TransferQueueTaskState task)
    {
        DateTimeOffset completedAt = DateTimeOffset.UtcNow;
        task.Status = TransferQueueTaskStatus.Canceled;
        task.Phase = TransferQueueProgressPhase.Canceled;
        task.Definition = task.Definition with { CanRetry = false };
        task.ResultMessage = "中止しました。安全に破棄できる残作業を終了しました。";
        task.PresentationResultMessage = UiText.Get("application.transfer_queue.aborted_safe_remainder");
        task.AppendExecutionLog($"{completedAt.ToLocalTime():HH:mm:ss.fff} {task.ResultMessage}{Environment.NewLine}", includeInCurrentAttempt: false);
        int attemptIndex = task.Attempts.FindLastIndex(item => item.Attempt == task.Attempt);
        if (attemptIndex >= 0)
        {
            task.Attempts[attemptIndex] = task.Attempts[attemptIndex] with
            {
                CompletedAt = completedAt,
                Status = TransferQueueTaskStatus.Canceled,
                ProcessedItems = task.CompletedActionIndexes.Count + task.ExplicitlySkippedActionIndexes.Count,
                ResultMessage = task.ResultMessage,
                PresentationResultMessage = task.PresentationResultMessage,
                ExecutionLog = task.Attempts[attemptIndex].ExecutionLog + task.ResultMessage + Environment.NewLine
            };
        }
    }

    private static bool CanSafelyDiscardAbortRemainder(TransferQueueTaskState task)
        => GetAbortRemainderRejectionReason(task) == TransferQueueActionRejectionReason.None;

    private static TransferQueueActionRejectionReason GetAbortRemainderRejectionReason(TransferQueueTaskState task)
    {
        if (task.Definition.Kind == FileOperationCommandKind.Copy)
        {
            foreach ((int actionIndex, TransferMoveFinalizationEvidence evidence) in task.MoveFinalizationEvidence)
            {
                if (task.CompletedActionIndexes.Contains(actionIndex)
                    || task.ExplicitlySkippedActionIndexes.Contains(actionIndex))
                {
                    continue;
                }

                if (evidence.Checkpoint.ItemCheckpoints is not { } itemCheckpoints
                    || itemCheckpoints.Values.Any(item => item.State == TransferItemExecutionState.Uncertain))
                {
                    return TransferQueueActionRejectionReason.CopyCheckpointUncertain;
                }
            }

            return TransferQueueActionRejectionReason.None;
        }

        if (task.Definition.Kind == FileOperationCommandKind.Move && task.MergeCleanupPending)
        {
            return TransferQueueActionRejectionReason.MoveCleanupPending;
        }

        foreach ((int actionIndex, TransferMoveFinalizationEvidence evidence) in task.MoveFinalizationEvidence)
        {
            if (task.CompletedActionIndexes.Contains(actionIndex)
                || task.ExplicitlySkippedActionIndexes.Contains(actionIndex))
            {
                continue;
            }
            if (CheckpointMayContainCommittedMutation(evidence.Checkpoint))
            {
                return TransferQueueActionRejectionReason.MoveCheckpointMayContainCommittedMutation;
            }
        }

        return TransferQueueActionRejectionReason.None;
    }

    public bool TryGetRunningTask(out Guid taskId, out string operationName, out bool cancelAccepted, out int attempt)
    {
        lock (_sync)
        {
            TransferQueueTaskState? running = _registeredOrder
                .Select(id => _tasks[id])
                .FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Running);
            if (running is null)
            {
                taskId = Guid.Empty;
                attempt = 0;
                operationName = "ファイル操作";
                cancelAccepted = false;
                return false;
            }
            taskId = running.Definition.Id;
            attempt = running.Attempt;
            operationName = running.Definition.OperationNameOverride
                ?? (running.Definition.Kind == FileOperationCommandKind.Move ? "Move" : "Copy");
            cancelAccepted = running.Cancellation?.IsAccepted == true;
            return true;
        }
    }

    public bool TryGetTaskAttempt(Guid id, out int attempt)
    {
        lock (_sync)
        {
            if (_tasks.TryGetValue(id, out TransferQueueTaskState? task))
            {
                attempt = task.Attempt;
                return true;
            }
        }
        attempt = 0;
        return false;
    }

    public void RecordCancellationMilestone(Guid id, int attempt, string milestone, string detail = "")
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Attempt != attempt)
            {
                return;
            }
            long elapsed = CancellationElapsedMilliseconds(task);
            task.AppendAttemptLog(attempt, $"{DateTimeOffset.Now:HH:mm:ss} {milestone} / attempt={attempt} / T1から{elapsed} ms{(string.IsNullOrWhiteSpace(detail) ? string.Empty : $" / {detail}")}{Environment.NewLine}");
        }
    }

    public void RecordCancellationWorkerStopped(
        Guid id,
        int attempt,
        bool verificationCompleted = true,
        string? verificationFailure = null)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Attempt != attempt
                || task.Cancellation?.IsAccepted != true
                || task.CancellationVerificationFinished)
            {
                return;
            }

            if (!task.CancellationEngineStoppedRecorded)
            {
                task.CancellationEngineStoppedRecorded = true;
                task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T3 転送engine停止確認 / attempt={attempt} / T1から{CancellationElapsedMilliseconds(task)} ms{Environment.NewLine}");
            }
            if (!task.CancellationVerificationStarted)
            {
                task.CancellationVerificationStarted = true;
                task.AppendExecutionLog($"{DateTimeOffset.Now:HH:mm:ss} T4 照合・後処理開始 / attempt={attempt} / T1から{CancellationElapsedMilliseconds(task)} ms{Environment.NewLine}");
            }
            task.CancellationVerificationFinished = true;
            task.AppendExecutionLog(verificationCompleted
                ? $"{DateTimeOffset.Now:HH:mm:ss} T4 照合・後処理終了 / attempt={attempt} / T1から{CancellationElapsedMilliseconds(task)} ms{Environment.NewLine}"
                : $"{DateTimeOffset.Now:HH:mm:ss} T4 照合・後処理失敗 / attempt={attempt} / T1から{CancellationElapsedMilliseconds(task)} ms / {verificationFailure ?? "後処理未完了"}{Environment.NewLine}");
        }
    }

    public void RecordUiTerminalApplied(Guid id, int attempt)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Attempt != attempt
                || task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running
                || !_uiTerminalApplied.Add((id, attempt)))
            {
                return;
            }
            string cancellationElapsed = task.CancellationAcceptedAtTimestamp.HasValue
                ? $" / T1から{CancellationElapsedMilliseconds(task)} ms"
                : string.Empty;
            task.AppendUiTerminalApplied($"{DateTimeOffset.Now:HH:mm:ss.fff} T6 UIへ{(task.Status == TransferQueueTaskStatus.Stopped ? "停止状態" : "終端状態")}を反映 / attempt={attempt}{cancellationElapsed}{Environment.NewLine}");
        }
    }

    private static long CancellationElapsedMilliseconds(TransferQueueTaskState task)
        => task.CancellationAcceptedAtTimestamp is { } acceptedAt
            ? Stopwatch.GetElapsedTime(acceptedAt).Ticks / TimeSpan.TicksPerMillisecond
            : -1;

    private void StartCancellationSignal(Guid id, int attempt, TransferAttemptCancellation cancellation)
    {
        long started = Stopwatch.GetTimestamp();
        RecordCancellationMilestone(id, attempt, "T2 取消signal開始");
        Task signal = cancellation.StartAcceptedSignal();
        _ = signal.ContinueWith(task =>
        {
            long elapsed = Stopwatch.GetElapsedTime(started).Ticks / TimeSpan.TicksPerMillisecond;
            string detail = task.IsFaulted
                ? $"signal callback失敗: {task.Exception?.GetBaseException().Message}"
                : $"signal callback完了: {elapsed} ms";
            RecordCancellationMilestone(id, attempt, "T2 取消signal完了", detail);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public bool Retry(Guid id, int? expectedAttempt = null)
    {
        lock (_sync)
        {
            if (_shutdownRequested
                || !_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || (expectedAttempt is { } requestedAttempt && task.Attempt != requestedAttempt)
                || !task.Definition.CanRetry
                || task.Status is not (TransferQueueTaskStatus.Stopped or TransferQueueTaskStatus.Failed or TransferQueueTaskStatus.Partial or TransferQueueTaskStatus.Canceled))
            {
                return false;
            }

            if (task.StopReason == TransferQueueStopReason.PriorityInterrupt
                && _tasks.Values.Any(item => item.Definition.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove
                    && item.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running))
            {
                return false;
            }
            bool decisionContinuation = task.Status == TransferQueueTaskStatus.Stopped
                && task.StopReason == TransferQueueStopReason.AwaitingDecision;
            RetryLocked(
                task,
                preserveCompletionCallback: decisionContinuation,
                prepend: decisionContinuation);
            return true;
        }
    }

    public bool RequeueAfterTransientReservationConflict(Guid id, int attempt)
    {
        lock (_sync)
        {
            if (_shutdownRequested
                || !_tasks.TryGetValue(id, out TransferQueueTaskState? task)
                || task.Status != TransferQueueTaskStatus.Running
                || task.Attempt != attempt
                || task.Cancellation?.IsAccepted == true)
            {
                return false;
            }

            task.Cancellation?.Dispose();
            task.Cancellation = null;
            task.Status = TransferQueueTaskStatus.Queued;
            task.Phase = TransferQueueProgressPhase.Queued;
            task.CurrentPath = null;
            task.CurrentFileBytes = null;
            task.CurrentFileTotalBytes = null;
            task.CurrentFilePercent = null;
            var remaining = _pending.ToArray();
            _pending.Clear();
            _pending.Enqueue(new PendingEntry(id, attempt));
            foreach (PendingEntry entry in remaining)
            {
                _pending.Enqueue(entry);
            }
            return true;
        }
    }

    public IReadOnlyList<TransferQueueTaskView> Snapshot()
    {
        lock (_sync)
        {
            return _draftOrder.Where(_drafts.ContainsKey).Select(id => _drafts[id].ToView())
                .Concat(_registeredOrder
                .Select(id => _tasks[id].ToView())
                )
                .Concat(_operationResultHistory)
                .ToArray();
        }
    }

    public IReadOnlyList<TransferQueueTaskView> ManagerProjectionSnapshot()
    {
        lock (_sync)
        {
            return _draftOrder.Where(_drafts.ContainsKey).Select(id => _drafts[id].ToView())
                .Concat(_registeredOrder
                    .Select(id => _tasks[id])
                    .Where(task => task.Definition.OriginKind != TransferQueueTaskOrigin.OrdinaryCopyMove
                        || task.Status is TransferQueueTaskStatus.Succeeded or TransferQueueTaskStatus.Partial
                            or TransferQueueTaskStatus.Failed or TransferQueueTaskStatus.Canceled or TransferQueueTaskStatus.Skipped)
                    .Select(task => task.ToView()))
                .Concat(_operationResultHistory)
                .ToArray();
        }
    }

    public TransferQueueTaskView RecordUndoRedoResult(
        string operationName,
        TransferQueueTaskStatus status,
        IReadOnlyList<string> sourcePaths,
        int processedItems,
        int totalItems,
        DateTimeOffset startedAt,
        DateTimeOffset completedAt,
        string resultMessage,
        string executionLog,
        int? successfulItems = null,
        string? presentationMessage = null,
        string? presentationOperationName = null)
    {
        string[] paths = sourcePaths.ToArray();
        var attempt = new TransferQueueAttemptView(
            1,
            startedAt,
            completedAt,
            status,
            processedItems,
            totalItems,
            null,
            null,
            presentationMessage ?? resultMessage,
            executionLog,
            successfulItems,
            presentationMessage);
        var result = new TransferQueueTaskView(
            Guid.NewGuid(),
            presentationOperationName ?? operationName,
            status,
            paths.Length == 1 ? Path.GetFileName(paths[0]) : UiText.Format("application.transfer_queue.item_count", paths.Length),
            UiText.Get("application.transfer_queue.individual_destination"),
            null,
            processedItems,
            totalItems,
            1,
            presentationMessage ?? resultMessage,
            executionLog,
            status switch
            {
                TransferQueueTaskStatus.Succeeded => TransferQueueProgressPhase.Completed,
                TransferQueueTaskStatus.Canceled => TransferQueueProgressPhase.Canceled,
                _ => TransferQueueProgressPhase.Unknown
            },
            null,
            null,
            null,
            null,
            null,
            paths,
            startedAt,
            CurrentAttemptStartedAt: startedAt,
            Attempts: [attempt],
            CurrentAttemptLog: executionLog,
            IsImmediateOperation: true,
            CanRetry: false,
            SuccessfulItems: successfulItems);

        lock (_sync)
        {
            _operationResultHistory.Add(result);
        }
        return result;
    }

}
