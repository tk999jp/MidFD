namespace MidFD.Models;

public enum FileOperationUndoRedoOperation
{
    Rename,
    Move,
    DeleteToMidFdTrash,
    CreateFromPaste,
    TransferCopy,
    TransferMove
}

public enum TransferItemKind
{
    Unspecified,
    Copy,
    Move,
    Overwrite
}

public sealed record FileOperationTransferUndoObjectSnapshot(
    string RelativePath,
    bool IsDirectory,
    bool IsReparsePoint,
    long Length,
    long CreationUtcTicks,
    long LastWriteUtcTicks,
    FileAttributes Attributes,
    uint VolumeSerialNumber,
    ulong FileIndex,
    uint ReparseTag,
    string LinkTarget);

public sealed record FileOperationTransferUndoStreamSnapshot(string Name, long Length);

public sealed record FileOperationTransferUndoStreamSetSnapshot(
    string RelativePath,
    bool EnumerationSupported,
    IReadOnlyList<FileOperationTransferUndoStreamSnapshot> Streams);

public sealed record FileOperationTransferUndoEvidence(
    IReadOnlyList<FileOperationTransferUndoObjectSnapshot> Objects,
    IReadOnlyList<FileOperationTransferUndoStreamSetSnapshot> StreamSets);

public sealed record FileOperationDirectoryIdentity(
    uint VolumeSerialNumber,
    ulong FileIndex,
    long CreationUtcTicks,
    FileAttributes Attributes);

public sealed record TransferSourceDirectoryIdentity(
    string Path,
    FileOperationDirectoryIdentity Identity);

public sealed class FileOperationUndoRedoItem
{
    public string BeforePath { get; init; } = string.Empty;
    public string AfterPath { get; init; } = string.Empty;
    public string BeforeName { get; init; } = string.Empty;
    public string AfterName { get; init; } = string.Empty;
    public string RecycleBinPath { get; set; } = string.Empty;
    public DateTime RecycleBinDeletedAtUtc { get; set; } = DateTime.MinValue;
    public long CreatedFileLength { get; init; } = -1;
    public long CreatedFileLastWriteTimeUtcTicks { get; init; } = 0;
    internal MidFD.Services.VerifiedObjectStamp? ExpectedCurrentObject { get; set; }
    public bool TransferIsUndone { get; set; }
    public TransferItemKind TransferKind { get; set; }
    public bool TransferIsDirectory { get; set; }
    public bool TransferIsCreatedDirectory { get; set; }
    public bool TransferIsRemovedSourceDirectory { get; set; }
    /// <summary>実行時に既存destinationを実際に置き換えたitem。Undo/Redoでは操作しない。</summary>
    public bool TransferWasOverwritten
    {
        get => TransferKind == TransferItemKind.Overwrite;
        set
        {
            if (value)
            {
                TransferKind = TransferItemKind.Overwrite;
            }
            else if (TransferKind == TransferItemKind.Overwrite)
            {
                TransferKind = TransferItemKind.Unspecified;
            }
        }
    }
    /// <summary>逆操作自体は成立したが、次の逆操作用Evidenceを安全に取得できなかったitem。</summary>
    public bool TransferUndoUnavailable { get; set; }
    /// <summary>利用者が逆操作の非適用を選択したitem。反対方向の履歴には含めない。</summary>
    public bool TransferUndoSkipped { get; set; }
    public string? TransferUndoSkipReason { get; set; }
    public long TransferRemovedSourceDirectoryLastWriteUtcTicks { get; set; }
    public FileAttributes TransferRemovedSourceDirectoryAttributes { get; set; }
    public FileOperationTransferUndoEvidence? TransferExpectedEvidence { get; set; }
    public FileOperationTransferUndoEvidence? TransferSourceEvidence { get; set; }
    /// <summary>Registered transfer task that produced this inverse item, when available.</summary>
    public Guid? TransferQueueTaskId { get; set; }
}

public sealed class FileOperationUndoRedoBatch
{
    public Guid OperationId { get; init; } = Guid.NewGuid();
    public FileOperationUndoRedoOperation Operation { get; init; } = FileOperationUndoRedoOperation.Rename;
    public IReadOnlyList<FileOperationUndoRedoItem> Items { get; set; } = Array.Empty<FileOperationUndoRedoItem>();
    public bool IsPartialCancellation { get; set; }
}
