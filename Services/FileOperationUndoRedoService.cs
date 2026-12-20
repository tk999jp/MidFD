using MidFD.Models;

namespace MidFD.Services;

/// <summary>
/// current session 限定の file operation Undo / Redo history を扱う。
/// </summary>
public sealed class FileOperationUndoRedoService
{
    private const int MaxBatchCount = 10;
    private readonly Stack<FileOperationUndoRedoBatch> _undoStack = new();
    private readonly Stack<FileOperationUndoRedoBatch> _redoStack = new();

    public event Action<FileOperationUndoRedoBatch>? BatchRecorded;
    public event Action<FileOperationUndoRedoBatch, bool>? UndoRedoCommitted;
    public event Action? HistoryChanged;

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public void RecordBatch(
        FileOperationUndoRedoOperation operation,
        IEnumerable<FileOperationUndoRedoItem> items,
        bool isPartialCancellation = false,
        Guid? operationId = null)
    {
        var normalizedItems = NormalizeItems(operation, items);
        bool isTransfer = operation is FileOperationUndoRedoOperation.TransferCopy or FileOperationUndoRedoOperation.TransferMove;
        bool hasTransferOutcome = isTransfer && normalizedItems.Count > 0;
        if (normalizedItems.Count == 0 && !hasTransferOutcome)
        {
            return;
        }

        // A new transfer mutation invalidates Redo even when every successful item
        // overwrote an existing destination and therefore has no inverse action.
        _redoStack.Clear();
        if (normalizedItems.Count == 0
            || (isTransfer && !HasTransferAction(normalizedItems, undo: true)))
        {
            HistoryChanged?.Invoke();
            return;
        }

        var batch = new FileOperationUndoRedoBatch
        {
            OperationId = operationId ?? Guid.NewGuid(),
            Operation = operation,
            Items = normalizedItems,
            IsPartialCancellation = isPartialCancellation
        };
        _undoStack.Push(batch);
        TrimStackToMax(_undoStack, MaxBatchCount);
        BatchRecorded?.Invoke(batch);
    }

    public void InvalidateRedoForTransferMutation()
    {
        if (_redoStack.Count == 0)
        {
            return;
        }
        _redoStack.Clear();
        HistoryChanged?.Invoke();
    }

    public void RecordTransferCopyBatch(IEnumerable<FileOperationUndoRedoItem> items, bool isPartialCancellation = false)
    {
        RecordBatch(FileOperationUndoRedoOperation.TransferCopy, items, isPartialCancellation);
    }

    public void RecordTransferMoveBatch(IEnumerable<FileOperationUndoRedoItem> items, bool isPartialCancellation = false)
    {
        RecordBatch(FileOperationUndoRedoOperation.TransferMove, items, isPartialCancellation);
    }

    public bool TryPeekUndo(out FileOperationUndoRedoBatch batch)
    {
        if (_undoStack.Count > 0)
        {
            batch = _undoStack.Peek();
            return true;
        }

        batch = new FileOperationUndoRedoBatch();
        return false;
    }

    public bool TryPeekRedo(out FileOperationUndoRedoBatch batch)
    {
        if (_redoStack.Count > 0)
        {
            batch = _redoStack.Peek();
            return true;
        }

        batch = new FileOperationUndoRedoBatch();
        return false;
    }

    internal bool TryDiscardTopPermanentlyUnavailableTransferBatch(
        bool undo,
        Guid expectedOperationId,
        bool hasPendingMoveCheckpoint,
        out int overwrittenCount,
        out int unavailableCount)
    {
        overwrittenCount = 0;
        unavailableCount = 0;
        Stack<FileOperationUndoRedoBatch> stack = undo ? _undoStack : _redoStack;
        if (hasPendingMoveCheckpoint
            || stack.Count == 0
            || stack.Peek().OperationId != expectedOperationId)
        {
            return false;
        }

        FileOperationUndoRedoBatch batch = stack.Peek();
        if (!IsTransferOperation(batch.Operation)
            || batch.Items.Count == 0
            || batch.Items.Any(item => !item.TransferWasOverwritten
                && !item.TransferUndoUnavailable
                && !item.TransferUndoSkipped))
        {
            return false;
        }

        batch = stack.Pop();
        overwrittenCount = batch.Items.Count(item => item.TransferWasOverwritten);
        unavailableCount = batch.Items.Count(item => !item.TransferWasOverwritten && item.TransferUndoUnavailable);
        HistoryChanged?.Invoke();
        return true;
    }

    public void CommitUndo()
    {
        if (_undoStack.Count == 0)
        {
            return;
        }

        FileOperationUndoRedoBatch popped = _undoStack.Pop();
        if (popped.Operation == FileOperationUndoRedoOperation.CreateFromPaste)
        {
            // 作成Undoは安全性優先でRedo対象にしない。
            UndoRedoCommitted?.Invoke(popped, true);
            return;
        }

        bool canRedo = !IsTransferOperation(popped.Operation) || HasTransferAction(popped.Items, undo: false);
        if (canRedo)
        {
            _redoStack.Push(popped);
            TrimStackToMax(_redoStack, MaxBatchCount);
        }
        UndoRedoCommitted?.Invoke(popped, true);
        if (IsTransferOperation(popped.Operation) && !canRedo)
        {
            HistoryChanged?.Invoke();
        }
    }

    public void CommitRedo()
    {
        if (_redoStack.Count == 0)
        {
            return;
        }

        FileOperationUndoRedoBatch popped = _redoStack.Pop();
        bool canUndo = !IsTransferOperation(popped.Operation) || HasTransferAction(popped.Items, undo: true);
        if (canUndo)
        {
            _undoStack.Push(popped);
            TrimStackToMax(_undoStack, MaxBatchCount);
        }
        UndoRedoCommitted?.Invoke(popped, false);
        if (IsTransferOperation(popped.Operation) && !canUndo)
        {
            HistoryChanged?.Invoke();
        }
    }

    public void Reset()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        HistoryChanged?.Invoke();
    }

    internal bool ContainsOperation(Guid operationId) =>
        _undoStack.Any(batch => batch.OperationId == operationId) ||
        _redoStack.Any(batch => batch.OperationId == operationId);

    public void ClearTrashDeleteBatches()
    {
        RemoveMatching(_undoStack, static batch => IsTrashDeleteOperation(batch.Operation));
        RemoveMatching(_redoStack, static batch => IsTrashDeleteOperation(batch.Operation));
        HistoryChanged?.Invoke();
    }

    public void PruneTrashDeleteItemsByRecycleBinPaths(IEnumerable<string> recycleBinPaths)
    {
        var pathSet = new HashSet<string>(
            recycleBinPaths.Where(path => !string.IsNullOrWhiteSpace(path)),
            StringComparer.OrdinalIgnoreCase);
        if (pathSet.Count == 0)
        {
            return;
        }

        PruneTrashDeleteItems(_undoStack, pathSet);
        PruneTrashDeleteItems(_redoStack, pathSet);
        HistoryChanged?.Invoke();
    }

    public static IReadOnlyList<FileOperationUndoRedoItem> CreateRenameBatch(IEnumerable<RenamePreviewItem> items)
    {
        return items
            .Where(item => item.WillRename)
            .Select(item => new FileOperationUndoRedoItem
            {
                BeforePath = item.SourcePath,
                AfterPath = item.DestinationPath,
                BeforeName = item.SourceName,
                AfterName = item.DestinationName,
                ExpectedCurrentObject = TryProbePresent(item.DestinationPath)
            })
            .ToList();
    }

    internal static IReadOnlyList<FileOperationUndoRedoItem> CreateRenameBatch(
        IEnumerable<(RenamePreviewItem Item, VerifiedObjectStamp Identity)> items)
    {
        return items
            .Where(pair => pair.Item.WillRename)
            .Select(pair => new FileOperationUndoRedoItem
            {
                BeforePath = pair.Item.SourcePath,
                AfterPath = pair.Item.DestinationPath,
                BeforeName = pair.Item.SourceName,
                AfterName = pair.Item.DestinationName,
                ExpectedCurrentObject = pair.Identity
            })
            .ToList();
    }

    private static VerifiedObjectStamp? TryProbePresent(string path)
    {
        ObjectProbeResult probe = VerifiedFileSystemOperations.Probe(path);
        return probe.Presence == ObjectPresence.Present ? probe.Stamp : null;
    }

    public static IReadOnlyList<FileOperationUndoRedoItem> CreateMoveBatch(IEnumerable<(string SourcePath, string DestinationPath)> items)
    {
        return items
            .Select(item => new FileOperationUndoRedoItem
            {
                BeforePath = item.SourcePath,
                AfterPath = item.DestinationPath,
                BeforeName = Path.GetFileName(item.SourcePath),
                AfterName = Path.GetFileName(item.DestinationPath)
            })
            .ToList();
    }

    public static IReadOnlyList<FileOperationUndoRedoItem> CreateDeleteToTrashBatch(IEnumerable<FileOperationUndoRedoItem> items)
    {
        return NormalizeItems(FileOperationUndoRedoOperation.DeleteToMidFdTrash, items);
    }

    internal static IReadOnlyList<FileOperationUndoRedoItem> CreateCreatedFilesBatch(IEnumerable<CreatedFileResult> createdFiles)
    {
        var result = new List<FileOperationUndoRedoItem>();
        foreach (CreatedFileResult created in createdFiles)
        {
            if (string.IsNullOrWhiteSpace(created.Path))
            {
                continue;
            }

            result.Add(new FileOperationUndoRedoItem
            {
                BeforePath = created.Path,
                BeforeName = Path.GetFileName(created.Path),
                CreatedFileLength = created.Identity.Snapshot.Length,
                CreatedFileLastWriteTimeUtcTicks = created.Identity.Snapshot.LastWriteUtcTicks,
                ExpectedCurrentObject = created.Identity
            });
        }

        return NormalizeItems(FileOperationUndoRedoOperation.CreateFromPaste, result);
    }

    public static IReadOnlyList<FileOperationUndoRedoItem> CreateCreatedFilesBatch(IEnumerable<string> paths)
    {
        var result = new List<FileOperationUndoRedoItem>();
        foreach (string? path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            ObjectProbeResult probe = VerifiedFileSystemOperations.Probe(path);
            if (probe.Presence != ObjectPresence.Present || probe.Stamp is not { } stamp)
            {
                continue;
            }

            result.Add(new FileOperationUndoRedoItem
            {
                BeforePath = path,
                BeforeName = Path.GetFileName(path),
                CreatedFileLength = stamp.Snapshot.Length,
                CreatedFileLastWriteTimeUtcTicks = stamp.Snapshot.LastWriteUtcTicks,
                ExpectedCurrentObject = stamp
            });
        }

        return NormalizeItems(FileOperationUndoRedoOperation.CreateFromPaste, result);
    }

    private static IReadOnlyList<FileOperationUndoRedoItem> NormalizeItems(IEnumerable<FileOperationUndoRedoItem> items)
    {
        return NormalizeItems(FileOperationUndoRedoOperation.Rename, items);
    }

    private static IReadOnlyList<FileOperationUndoRedoItem> NormalizeItems(
        FileOperationUndoRedoOperation operation,
        IEnumerable<FileOperationUndoRedoItem> items)
    {
        return items
            .Where(item => IsValidUndoRedoItem(operation, item))
            .Select(item => new FileOperationUndoRedoItem
            {
                BeforePath = item.BeforePath,
                AfterPath = item.AfterPath,
                BeforeName = item.BeforeName,
                AfterName = item.AfterName,
                RecycleBinPath = item.RecycleBinPath,
                RecycleBinDeletedAtUtc = item.RecycleBinDeletedAtUtc,
                CreatedFileLength = item.CreatedFileLength,
                CreatedFileLastWriteTimeUtcTicks = item.CreatedFileLastWriteTimeUtcTicks,
                ExpectedCurrentObject = item.ExpectedCurrentObject,
                TransferIsUndone = item.TransferIsUndone,
                TransferKind = GetTransferKind(operation, item),
                TransferIsDirectory = item.TransferIsDirectory,
                TransferIsCreatedDirectory = item.TransferIsCreatedDirectory,
                TransferIsRemovedSourceDirectory = item.TransferIsRemovedSourceDirectory,
                TransferUndoUnavailable = item.TransferUndoUnavailable,
                TransferUndoSkipped = item.TransferUndoSkipped,
                TransferUndoSkipReason = item.TransferUndoSkipReason,
                TransferRemovedSourceDirectoryLastWriteUtcTicks = item.TransferRemovedSourceDirectoryLastWriteUtcTicks,
                TransferRemovedSourceDirectoryAttributes = item.TransferRemovedSourceDirectoryAttributes,
                TransferExpectedEvidence = item.TransferExpectedEvidence,
                TransferSourceEvidence = item.TransferSourceEvidence,
                TransferQueueTaskId = item.TransferQueueTaskId
            })
            .ToList();
    }

    internal int SupersedePartialMoveCopyItems(
        Guid taskId,
        IEnumerable<FileOperationUndoRedoItem> finalizedMoveItems)
    {
        var keys = finalizedMoveItems
            .Where(item => item.TransferKind == TransferItemKind.Move)
            .Select(item => (Source: item.BeforePath, Destination: item.AfterPath))
            .ToHashSet(new TransferUndoPathPairComparer());
        if (keys.Count == 0) return 0;

        int changed = 0;
        foreach (Stack<FileOperationUndoRedoBatch> stack in new[] { _undoStack, _redoStack })
        {
            foreach (FileOperationUndoRedoBatch batch in stack)
            {
                foreach (FileOperationUndoRedoItem item in batch.Items)
                {
                    if (item.TransferQueueTaskId == taskId
                        && item.TransferKind == TransferItemKind.Copy
                        && keys.Contains((item.BeforePath, item.AfterPath)))
                    {
                        item.TransferUndoSkipped = true;
                        item.TransferUndoSkipReason = "同一転送Taskの再開で移動先がMove履歴へ引き継がれました。";
                        changed++;
                    }
                }
            }
        }

        if (changed > 0) HistoryChanged?.Invoke();
        return changed;
    }

    private sealed class TransferUndoPathPairComparer : IEqualityComparer<(string Source, string Destination)>
    {
        public bool Equals((string Source, string Destination) x, (string Source, string Destination) y)
            => string.Equals(x.Source, y.Source, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.Destination, y.Destination, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Source, string Destination) value)
            => HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(value.Source),
                StringComparer.OrdinalIgnoreCase.GetHashCode(value.Destination));
    }

    private static bool IsValidUndoRedoItem(FileOperationUndoRedoOperation operation, FileOperationUndoRedoItem item)
    {
        if (string.IsNullOrWhiteSpace(item.BeforePath))
        {
            return false;
        }

        if (operation == FileOperationUndoRedoOperation.DeleteToMidFdTrash)
        {
            return !string.IsNullOrWhiteSpace(item.RecycleBinPath);
        }

        if (operation == FileOperationUndoRedoOperation.CreateFromPaste)
        {
            return !string.IsNullOrWhiteSpace(item.BeforePath) &&
                   item.CreatedFileLength >= 0 &&
                   item.CreatedFileLastWriteTimeUtcTicks > 0;
        }

        if (operation is FileOperationUndoRedoOperation.TransferMove or FileOperationUndoRedoOperation.TransferCopy)
        {
            TransferItemKind kind = GetTransferKind(operation, item);
            if (item.TransferIsRemovedSourceDirectory)
            {
                return !string.IsNullOrWhiteSpace(item.BeforePath);
            }
            if (kind == TransferItemKind.Overwrite || item.TransferUndoUnavailable)
            {
                return !string.IsNullOrWhiteSpace(item.AfterPath)
                    && !string.Equals(item.BeforePath, item.AfterPath, StringComparison.OrdinalIgnoreCase);
            }
            return !string.IsNullOrWhiteSpace(item.AfterPath)
                && !string.Equals(item.BeforePath, item.AfterPath, StringComparison.OrdinalIgnoreCase)
                && item.TransferExpectedEvidence is { Objects.Count: > 0 }
                && (kind != TransferItemKind.Copy
                    || item.TransferIsCreatedDirectory
                    || item.TransferSourceEvidence is { Objects.Count: > 0 });
        }

        return
            !string.IsNullOrWhiteSpace(item.AfterPath) &&
            !string.Equals(item.BeforePath, item.AfterPath, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTrashDeleteOperation(FileOperationUndoRedoOperation operation)
    {
        return operation == FileOperationUndoRedoOperation.DeleteToMidFdTrash;
    }

    private static bool IsTransferOperation(FileOperationUndoRedoOperation operation) =>
        operation is FileOperationUndoRedoOperation.TransferCopy or FileOperationUndoRedoOperation.TransferMove;

    private static bool HasTransferAction(IEnumerable<FileOperationUndoRedoItem> items, bool undo) =>
        items.Any(item =>
            item.TransferKind != TransferItemKind.Overwrite
            && !item.TransferUndoUnavailable
            && !item.TransferUndoSkipped
            && item.TransferIsUndone != undo);

    private static TransferItemKind GetTransferKind(
        FileOperationUndoRedoOperation operation,
        FileOperationUndoRedoItem item)
    {
        if (item.TransferKind != TransferItemKind.Unspecified)
        {
            return item.TransferKind;
        }
        if (item.TransferWasOverwritten)
        {
            return TransferItemKind.Overwrite;
        }
        return operation == FileOperationUndoRedoOperation.TransferMove
            ? TransferItemKind.Move
            : TransferItemKind.Copy;
    }

    private static void RemoveMatching(
        Stack<FileOperationUndoRedoBatch> stack,
        Func<FileOperationUndoRedoBatch, bool> predicate)
    {
        var preserved = stack
            .Where(batch => !predicate(batch))
            .Reverse()
            .ToList();
        stack.Clear();
        foreach (FileOperationUndoRedoBatch batch in preserved)
        {
            stack.Push(batch);
        }
    }

    private static void PruneTrashDeleteItems(Stack<FileOperationUndoRedoBatch> stack, HashSet<string> recycleBinPaths)
    {
        var preserved = new List<FileOperationUndoRedoBatch>();
        foreach (FileOperationUndoRedoBatch batch in stack.Reverse())
        {
            if (batch.Operation != FileOperationUndoRedoOperation.DeleteToMidFdTrash)
            {
                preserved.Add(batch);
                continue;
            }

            var filteredItems = batch.Items
                .Where(item => string.IsNullOrWhiteSpace(item.RecycleBinPath) || !recycleBinPaths.Contains(item.RecycleBinPath))
                .ToList();

            if (filteredItems.Count == 0)
            {
                continue;
            }

            preserved.Add(new FileOperationUndoRedoBatch
            {
                OperationId = batch.OperationId,
                Operation = batch.Operation,
                Items = filteredItems,
                IsPartialCancellation = batch.IsPartialCancellation
            });
        }

        stack.Clear();
        foreach (FileOperationUndoRedoBatch batch in preserved)
        {
            stack.Push(batch);
        }
    }

    private static void TrimStackToMax(Stack<FileOperationUndoRedoBatch> stack, int maxCount)
    {
        if (maxCount <= 0 || stack.Count <= maxCount)
        {
            return;
        }

        List<FileOperationUndoRedoBatch> orderedOldestFirst = stack.Reverse().ToList();
        var preserved = orderedOldestFirst.Skip(stack.Count - maxCount).ToList();
        stack.Clear();
        foreach (FileOperationUndoRedoBatch batch in preserved)
        {
            stack.Push(batch);
        }
    }

}
