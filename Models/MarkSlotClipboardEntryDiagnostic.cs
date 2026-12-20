namespace MidFD.Models;

public enum MarkSlotClipboardEntryDiagnosticKind
{
    RecoveredDescription,
    MissingFile,
    Directory,
    Duplicate,
    SyntaxInvalid,
    OutsideRepository,
    Ambiguous,
    ResultNotFound,
    ResultFenceUnclosed,
    ChangeSectionNotFound,
    MalformedChangeSection,
    NoFilesListed,
    RepositoryRootUnavailable,
    CountMismatch
}

public sealed record MarkSlotClipboardEntryDiagnostic(
    string RawEntry,
    MarkSlotClipboardEntryDiagnosticKind Kind,
    string? CandidatePath = null,
    int? LineNumber = null,
    string? Message = null);
