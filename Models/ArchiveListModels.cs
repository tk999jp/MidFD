namespace MidFD.Models;

public sealed class ArchiveEntry
{
    public string EntryPath { get; init; } = string.Empty;
    public string RawEntryPath { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool IsDirectory { get; init; }
    public long? Size { get; init; }
    public DateTime? ModifiedAt { get; init; }
    public bool IsSyntheticDirectory { get; init; }
}

public sealed class ArchiveListResult
{
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }
    public string? SevenZipPath { get; init; }
    public IReadOnlyList<ArchiveEntry> Entries { get; init; } = Array.Empty<ArchiveEntry>();
}

public sealed class ArchiveExtractRequest
{
    public string ArchivePath { get; init; } = string.Empty;
    public string DestinationDirectory { get; init; } = string.Empty;
    public IReadOnlyList<string> EntryPaths { get; init; } = Array.Empty<string>();
    public bool ExtractAll { get; init; }
}

public sealed class ArchiveExtractDestinationOptions
{
    public string BaseDirectory { get; init; } = string.Empty;
    public bool CreateArchiveRootDirectory { get; init; }
}

public enum ArchiveExecutionFailureKind
{
    None,
    ProcessFailed,
    DestinationUnavailable,
    Canceled,
    ProcessStartFailed,
    ExecutionFailed,
    OutputLimitExceeded,
    OutputCallbackFailed
}

public enum ArchiveExtractionBackend
{
    None,
    ZipFallback,
    TarFallback,
    SevenZip
}

public sealed record ArchiveCommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    ArchiveExecutionFailureKind FailureKind = ArchiveExecutionFailureKind.None,
    string? DiagnosticMessage = null)
{
    public string Output => StandardOutput;

    // Retains the legacy combined error view while StandardError remains the unmodified process stream.
    public string Error => string.IsNullOrEmpty(DiagnosticMessage)
        ? StandardError
        : string.IsNullOrEmpty(StandardError)
            ? DiagnosticMessage
            : DiagnosticMessage + Environment.NewLine + StandardError;

    public (int ExitCode, string Output, string Error) ToLegacyTuple() => (ExitCode, Output, Error);
}

public sealed class ArchiveExtractResult
{
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }
    public string? SevenZipPath { get; init; }
    public string DestinationDirectory { get; init; } = string.Empty;
    public int ExtractedEntryCount { get; init; }
    public int OverwrittenEntryCount { get; init; }
    public IReadOnlyList<string> CommittedEntryPaths { get; init; } = Array.Empty<string>();
    public bool IsUncertain { get; init; }
    public ArchiveExtractionBackend Backend { get; init; }
    public ArchiveExecutionFailureKind FailureKind { get; init; }
    public int? ExitCode { get; init; }
    public string StandardOutput { get; init; } = string.Empty;
    public string StandardError { get; init; } = string.Empty;
    public string? DiagnosticMessage { get; init; }
}
