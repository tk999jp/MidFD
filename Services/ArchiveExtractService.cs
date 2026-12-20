using MidFD.Helpers;
using MidFD.Models;
using MidFD.Runtime;

namespace MidFD.Services;

internal sealed class ExtractionCommitUncertainException : IOException
{
    public ExtractionCommitUncertainException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

internal sealed class ArchiveExtractionProgressTracker
{
    private readonly object _lock = new();
    private readonly List<string> _committedPaths = new();
    private int _overwrittenCount;
    private bool _isUncertain;

    public void RecordCommitted(string destinationPath, bool overwritten)
    {
        lock (_lock)
        {
            _committedPaths.Add(destinationPath);
            if (overwritten)
            {
                _overwrittenCount++;
            }
        }
    }

    public void MarkUncertain()
    {
        lock (_lock)
        {
            _isUncertain = true;
        }
    }

    public (int CommittedCount, int OverwrittenCount, IReadOnlyList<string> CommittedPaths, bool IsUncertain) Snapshot()
    {
        lock (_lock)
        {
            return (_committedPaths.Count, _overwrittenCount, _committedPaths.ToArray(), _isUncertain);
        }
    }
}

internal sealed class ArchiveExtractionPrePublishCancellationTestSeam
{
    private readonly CancellationTokenSource _cancellation;

    internal ArchiveExtractionPrePublishCancellationTestSeam(CancellationTokenSource cancellation)
    {
        _cancellation = cancellation ?? throw new ArgumentNullException(nameof(cancellation));
    }

    internal ArchiveCommandResult? SuccessfulProcessResult { get; private set; }

    internal void CancelAfterSuccessfulProcess(ArchiveCommandResult processResult)
    {
        SuccessfulProcessResult = processResult;
        _cancellation.Cancel();
    }
}

internal sealed record ArchiveExtractionPlan(
    string ArchivePath,
    string DestinationRoot,
    ArchiveExtractionBackend Backend,
    string? SevenZipPath,
    bool ExtractAll,
    IReadOnlyList<string> Entries,
    IReadOnlyDictionary<string, DestinationExpectation> DestinationExpectations,
    IReadOnlyDictionary<string, bool> CollisionDecisions,
    IReadOnlyList<string> UnknownDestinationPaths);

public static class ArchiveExtractService
{
    internal static ArchiveExtractionPlan PrepareExtraction(
        string? configuredSevenZipPath,
        ArchiveExtractRequest request,
        CancellationToken token = default)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        token.ThrowIfCancellationRequested();

        string destRoot = string.IsNullOrWhiteSpace(request.DestinationDirectory)
            ? string.Empty
            : Path.GetFullPath(request.DestinationDirectory);
        string[] entryPaths = request.EntryPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        string? sevenZipPath = SevenZipService.ResolveExecutable(configuredSevenZipPath);
        ArchiveExtractionBackend backend;
        if (!string.IsNullOrWhiteSpace(sevenZipPath))
        {
            backend = ArchiveExtractionBackend.SevenZip;
        }
        else if (string.Equals(Path.GetExtension(request.ArchivePath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            backend = ArchiveExtractionBackend.ZipFallback;
        }
        else if (ArchiveFileTypeHelper.CanUseTarFallbackForUnpack(request.ArchivePath) && TarFallbackService.IsAvailable())
        {
            backend = ArchiveExtractionBackend.TarFallback;
        }
        else
        {
            backend = ArchiveExtractionBackend.None;
        }

        var expectations = new Dictionary<string, DestinationExpectation>(StringComparer.OrdinalIgnoreCase);
        var decisions = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var unknownPaths = new List<string>();
        if (!string.IsNullOrEmpty(destRoot) && File.Exists(request.ArchivePath))
        {
            IReadOnlyList<string> candidateEntries = EnumerateCandidateEntries(request, backend, sevenZipPath, entryPaths, token);
            string rootWithSep = destRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (string rawEntry in candidateEntries)
            {
                token.ThrowIfCancellationRequested();
                string rel = rawEntry.Replace('\\', '/').TrimStart('/');
                if (string.IsNullOrWhiteSpace(rel) || rel.EndsWith('/')) continue;
                string fullDest = Path.GetFullPath(Path.Combine(destRoot, rel));
                if (!fullDest.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)) continue;

                ObjectProbeResult probe = VerifiedFileSystemOperations.Probe(fullDest);
                if (probe.Presence == ObjectPresence.Missing)
                {
                    expectations[fullDest] = DestinationExpectation.ExpectMissing(fullDest);
                    decisions[fullDest] = false;
                }
                else if (probe.Presence == ObjectPresence.Present && probe.Stamp is { } existingStamp)
                {
                    // PrepareExtraction never grants overwrite approval on its own.
                    expectations[fullDest] = DestinationExpectation.ExpectExisting(fullDest, existingStamp, replaceApproved: false);
                    decisions[fullDest] = false;
                }
                else
                {
                    // Never treat Unknown as Missing.
                    unknownPaths.Add(fullDest);
                }
            }
        }

        return new ArchiveExtractionPlan(
            request.ArchivePath,
            destRoot,
            backend,
            sevenZipPath,
            request.ExtractAll,
            entryPaths,
            expectations,
            decisions,
            unknownPaths);
    }

    internal static ArchiveExtractionPlan ApprovePlan(ArchiveExtractionPlan plan, bool approveExistingOverwrite)
    {
        var updatedExpectations = new Dictionary<string, DestinationExpectation>(StringComparer.OrdinalIgnoreCase);
        var updatedDecisions = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach ((string path, DestinationExpectation exp) in plan.DestinationExpectations)
        {
            if (exp.ExistingObject is { } existing)
            {
                updatedExpectations[path] = DestinationExpectation.ExpectExisting(path, existing, approveExistingOverwrite);
                updatedDecisions[path] = approveExistingOverwrite;
            }
            else
            {
                updatedExpectations[path] = exp;
                updatedDecisions[path] = false;
            }
        }

        return plan with
        {
            DestinationExpectations = updatedExpectations,
            CollisionDecisions = updatedDecisions
        };
    }

    private static IReadOnlyList<string> EnumerateCandidateEntries(
        ArchiveExtractRequest request,
        ArchiveExtractionBackend backend,
        string? sevenZipPath,
        string[] selectedEntryPaths,
        CancellationToken token)
    {
        if (!request.ExtractAll)
        {
            return selectedEntryPaths;
        }

        try
        {
            if (backend == ArchiveExtractionBackend.ZipFallback)
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(request.ArchivePath);
                return zip.Entries
                    .Select(e => e.FullName.Replace('\\', '/').TrimStart('/'))
                    .Where(n => !string.IsNullOrWhiteSpace(n) && !n.EndsWith('/'))
                    .ToArray();
            }

            if (backend == ArchiveExtractionBackend.SevenZip && !string.IsNullOrWhiteSpace(sevenZipPath))
            {
                (int exitCode, string output, _) = SevenZipService.List(sevenZipPath, request.ArchivePath, token);
                if (exitCode == 0 && !string.IsNullOrWhiteSpace(output))
                {
                    return output
                        .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Where(line => line.StartsWith("Path = ", StringComparison.Ordinal))
                        .Select(line => line["Path = ".Length..].Trim())
                        .Where(p => !string.IsNullOrWhiteSpace(p) && !string.Equals(Path.GetFullPath(p), Path.GetFullPath(request.ArchivePath), StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                }
            }

            if (backend == ArchiveExtractionBackend.TarFallback)
            {
                (int exitCode, string output, _) = TarFallbackService.List(request.ArchivePath, token);
                if (exitCode == 0 && !string.IsNullOrWhiteSpace(output))
                {
                    return output
                        .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(line => line.Trim())
                        .Where(p => !string.IsNullOrWhiteSpace(p) && !p.EndsWith('/'))
                        .ToArray();
                }
            }
        }
        catch
        {
            // Enumeration failure leaves expectations empty; strict checks below reject unexpected existing destinations.
        }

        return Array.Empty<string>();
    }

    internal static ArchiveExtractResult ExecuteExtraction(
        ArchiveExtractionPlan approvedPlan,
        CancellationToken token = default,
        Action<string>? onOutputLine = null,
        ArchiveExtractionPrePublishCancellationTestSeam? prePublishCancellationTestSeam = null)
    {
        if (approvedPlan == null) throw new ArgumentNullException(nameof(approvedPlan));
        token.ThrowIfCancellationRequested();

        if (approvedPlan.UnknownDestinationPaths.Count > 0)
        {
            string firstUnknown = approvedPlan.UnknownDestinationPaths[0];
            return new ArchiveExtractResult
            {
                Success = false,
                DestinationDirectory = approvedPlan.DestinationRoot,
                Backend = approvedPlan.Backend,
                FailureKind = ArchiveExecutionFailureKind.ExecutionFailed,
                ErrorMessage = $"展開先の状態を確認できないため中止しました: {firstUnknown}",
                DiagnosticMessage = $"Unknown destination state: {firstUnknown}"
            };
        }

        if (string.IsNullOrWhiteSpace(approvedPlan.ArchivePath) || !File.Exists(approvedPlan.ArchivePath))
        {
            return new ArchiveExtractResult
            {
                Success = false,
                ErrorMessage = UiText.Get("archive.extract.archiveMissing"),
                DestinationDirectory = approvedPlan.DestinationRoot
            };
        }

        if (string.IsNullOrWhiteSpace(approvedPlan.DestinationRoot))
        {
            return new ArchiveExtractResult
            {
                Success = false,
                ErrorMessage = UiText.Get("archive.extract.destinationRequired"),
                DestinationDirectory = approvedPlan.DestinationRoot
            };
        }

        if (!approvedPlan.ExtractAll && approvedPlan.Entries.Count == 0)
        {
            return new ArchiveExtractResult
            {
                Success = false,
                ErrorMessage = UiText.Get("archive.extract.entriesRequired"),
                DestinationDirectory = approvedPlan.DestinationRoot
            };
        }

        IReadOnlyDictionary<string, DestinationExpectation> approvedExpectations = approvedPlan.DestinationExpectations;
        var tracker = new ArchiveExtractionProgressTracker();

        if (approvedPlan.Backend == ArchiveExtractionBackend.ZipFallback)
        {
            try
            {
                Directory.CreateDirectory(approvedPlan.DestinationRoot);
                var entriesToExtract = approvedPlan.ExtractAll ? null : approvedPlan.Entries;
                ZipFallbackService.UnpackCore(
                    approvedPlan.ArchivePath,
                    approvedPlan.DestinationRoot,
                    entriesToExtract,
                    approvedExpectations,
                    token,
                    onOutputLine,
                    tracker);
                var snap = tracker.Snapshot();
                return new ArchiveExtractResult
                {
                    Success = true,
                    Backend = ArchiveExtractionBackend.ZipFallback,
                    DestinationDirectory = approvedPlan.DestinationRoot,
                    ExtractedEntryCount = snap.CommittedCount,
                    OverwrittenEntryCount = snap.OverwrittenCount,
                    CommittedEntryPaths = snap.CommittedPaths,
                    IsUncertain = snap.IsUncertain
                };
            }
            catch (OperationCanceledException)
            {
                var snap = tracker.Snapshot();
                if (snap.CommittedCount == 0 && !snap.IsUncertain) throw;
                return new ArchiveExtractResult
                {
                    Success = false,
                    ErrorMessage = $"解凍を中止しました（確定 {snap.CommittedCount} 件、うち上書き {snap.OverwrittenCount} 件）。",
                    DestinationDirectory = approvedPlan.DestinationRoot,
                    Backend = ArchiveExtractionBackend.ZipFallback,
                    FailureKind = ArchiveExecutionFailureKind.Canceled,
                    ExtractedEntryCount = snap.CommittedCount,
                    OverwrittenEntryCount = snap.OverwrittenCount,
                    CommittedEntryPaths = snap.CommittedPaths,
                    IsUncertain = snap.IsUncertain
                };
            }
            catch (Exception ex)
            {
                var snap = tracker.Snapshot();
                bool uncertain = snap.IsUncertain || ex is ExtractionCommitUncertainException;
                return new ArchiveExtractResult
                {
                    Success = false,
                    ErrorMessage = uncertain
                        ? $"展開先の確定状態が不明なため残存物を保持しました（確定 {snap.CommittedCount} 件、うち上書き {snap.OverwrittenCount} 件）: {ex.Message}"
                        : UiText.Format("archive.extract.zipFailed", ex.Message),
                    DestinationDirectory = approvedPlan.DestinationRoot,
                    Backend = ArchiveExtractionBackend.ZipFallback,
                    FailureKind = ArchiveExecutionFailureKind.ExecutionFailed,
                    DiagnosticMessage = uncertain ? $"[Uncertain] {ex.Message}" : ex.Message,
                    ExtractedEntryCount = snap.CommittedCount,
                    OverwrittenEntryCount = snap.OverwrittenCount,
                    CommittedEntryPaths = snap.CommittedPaths,
                    IsUncertain = uncertain
                };
            }
        }

        if (approvedPlan.Backend == ArchiveExtractionBackend.TarFallback)
        {
            try
            {
                var entriesToExtract = approvedPlan.ExtractAll ? null : approvedPlan.Entries;
                ArchiveCommandResult res = TarFallbackService.UnpackWithExpectations(
                    approvedPlan.ArchivePath,
                    approvedPlan.DestinationRoot,
                    entriesToExtract,
                    approvedExpectations,
                    token,
                    onOutputLine,
                    tracker,
                    prePublishCancellationTestSeam);
                var snap = tracker.Snapshot();
                if (res.ExitCode == 0)
                {
                    return new ArchiveExtractResult
                    {
                        Success = true,
                        Backend = ArchiveExtractionBackend.TarFallback,
                        DestinationDirectory = approvedPlan.DestinationRoot,
                        ExitCode = res.ExitCode,
                        StandardOutput = res.StandardOutput,
                        StandardError = res.StandardError,
                        DiagnosticMessage = res.DiagnosticMessage,
                        ExtractedEntryCount = snap.CommittedCount,
                        OverwrittenEntryCount = snap.OverwrittenCount,
                        CommittedEntryPaths = snap.CommittedPaths,
                        IsUncertain = snap.IsUncertain
                    };
                }

                return new ArchiveExtractResult
                {
                    Success = false,
                    DestinationDirectory = approvedPlan.DestinationRoot,
                    Backend = ArchiveExtractionBackend.TarFallback,
                    FailureKind = res.FailureKind,
                    ExitCode = res.ExitCode,
                    StandardOutput = res.StandardOutput,
                    StandardError = res.StandardError,
                    DiagnosticMessage = res.DiagnosticMessage,
                    ExtractedEntryCount = snap.CommittedCount,
                    OverwrittenEntryCount = snap.OverwrittenCount,
                    CommittedEntryPaths = snap.CommittedPaths,
                    IsUncertain = snap.IsUncertain
                };
            }
            catch (OperationCanceledException)
            {
                var snap = tracker.Snapshot();
                if (snap.CommittedCount == 0 && !snap.IsUncertain) throw;
                return new ArchiveExtractResult
                {
                    Success = false,
                    ErrorMessage = $"解凍を中止しました（確定 {snap.CommittedCount} 件、うち上書き {snap.OverwrittenCount} 件）。",
                    DestinationDirectory = approvedPlan.DestinationRoot,
                    Backend = ArchiveExtractionBackend.TarFallback,
                    FailureKind = ArchiveExecutionFailureKind.Canceled,
                    ExtractedEntryCount = snap.CommittedCount,
                    OverwrittenEntryCount = snap.OverwrittenCount,
                    CommittedEntryPaths = snap.CommittedPaths,
                    IsUncertain = snap.IsUncertain
                };
            }
            catch (Exception ex)
            {
                var snap = tracker.Snapshot();
                bool uncertain = snap.IsUncertain || ex is ExtractionCommitUncertainException;
                return new ArchiveExtractResult
                {
                    Success = false,
                    ErrorMessage = uncertain
                        ? $"展開先の確定状態が不明なため残存物を保持しました（確定 {snap.CommittedCount} 件、うち上書き {snap.OverwrittenCount} 件）: {ex.Message}"
                        : UiText.Format("archive.extract.tarFailed", ex.Message),
                    DestinationDirectory = approvedPlan.DestinationRoot,
                    Backend = ArchiveExtractionBackend.TarFallback,
                    FailureKind = ArchiveExecutionFailureKind.ExecutionFailed,
                    DiagnosticMessage = uncertain ? $"[Uncertain] {ex.Message}" : ex.Message,
                    ExtractedEntryCount = snap.CommittedCount,
                    OverwrittenEntryCount = snap.OverwrittenCount,
                    CommittedEntryPaths = snap.CommittedPaths,
                    IsUncertain = uncertain
                };
            }
        }

        if (approvedPlan.Backend == ArchiveExtractionBackend.SevenZip && !string.IsNullOrWhiteSpace(approvedPlan.SevenZipPath))
        {
            try
            {
                Directory.CreateDirectory(approvedPlan.DestinationRoot);
                ArchiveCommandResult commandResult = approvedPlan.ExtractAll
                    ? SevenZipService.UnpackWithExpectations(approvedPlan.SevenZipPath, approvedPlan.ArchivePath, approvedPlan.DestinationRoot, approvedExpectations, token, onOutputLine, tracker, prePublishCancellationTestSeam)
                    : SevenZipService.ExtractSelectionWithExpectations(approvedPlan.SevenZipPath, approvedPlan.ArchivePath, approvedPlan.DestinationRoot, approvedPlan.Entries, approvedExpectations, token, onOutputLine, tracker, prePublishCancellationTestSeam);
                var snap = tracker.Snapshot();

                if (commandResult.ExitCode != 0)
                {
                    LogService.Error($"ArchiveExtractService: extract failed. Archive={approvedPlan.ArchivePath}\nError: {commandResult.Error}");
                    return new ArchiveExtractResult
                    {
                        Success = false,
                        ErrorMessage = UiText.Get("archive.extract.failedGeneric"),
                        DestinationDirectory = approvedPlan.DestinationRoot,
                        SevenZipPath = approvedPlan.SevenZipPath,
                        ExtractedEntryCount = snap.CommittedCount,
                        OverwrittenEntryCount = snap.OverwrittenCount,
                        CommittedEntryPaths = snap.CommittedPaths,
                        IsUncertain = snap.IsUncertain,
                        Backend = ArchiveExtractionBackend.SevenZip,
                        FailureKind = commandResult.FailureKind,
                        ExitCode = commandResult.ExitCode,
                        StandardOutput = commandResult.StandardOutput,
                        StandardError = commandResult.StandardError,
                        DiagnosticMessage = commandResult.DiagnosticMessage
                    };
                }

                return new ArchiveExtractResult
                {
                    Success = true,
                    DestinationDirectory = approvedPlan.DestinationRoot,
                    SevenZipPath = approvedPlan.SevenZipPath,
                    ExtractedEntryCount = snap.CommittedCount,
                    OverwrittenEntryCount = snap.OverwrittenCount,
                    CommittedEntryPaths = snap.CommittedPaths,
                    IsUncertain = snap.IsUncertain,
                    Backend = ArchiveExtractionBackend.SevenZip,
                    FailureKind = commandResult.FailureKind,
                    ExitCode = commandResult.ExitCode,
                    StandardOutput = commandResult.StandardOutput,
                    StandardError = commandResult.StandardError,
                    DiagnosticMessage = commandResult.DiagnosticMessage
                };
            }
            catch (OperationCanceledException)
            {
                var snap = tracker.Snapshot();
                if (snap.CommittedCount == 0 && !snap.IsUncertain) throw;
                return new ArchiveExtractResult
                {
                    Success = false,
                    ErrorMessage = $"解凍を中止しました（確定 {snap.CommittedCount} 件、うち上書き {snap.OverwrittenCount} 件）。",
                    DestinationDirectory = approvedPlan.DestinationRoot,
                    SevenZipPath = approvedPlan.SevenZipPath,
                    Backend = ArchiveExtractionBackend.SevenZip,
                    FailureKind = ArchiveExecutionFailureKind.Canceled,
                    ExtractedEntryCount = snap.CommittedCount,
                    OverwrittenEntryCount = snap.OverwrittenCount,
                    CommittedEntryPaths = snap.CommittedPaths,
                    IsUncertain = snap.IsUncertain
                };
            }
            catch (Exception ex)
            {
                var snap = tracker.Snapshot();
                bool uncertain = snap.IsUncertain || ex is ExtractionCommitUncertainException;
                LogService.Error($"ArchiveExtractService: unexpected failure. Archive={approvedPlan.ArchivePath}", ex);
                return new ArchiveExtractResult
                {
                    Success = false,
                    ErrorMessage = uncertain
                        ? $"展開先の確定状態が不明なため残存物を保持しました（確定 {snap.CommittedCount} 件、うち上書き {snap.OverwrittenCount} 件）: {ex.Message}"
                        : UiText.Format("archive.extract.failed", ex.Message),
                    DestinationDirectory = approvedPlan.DestinationRoot,
                    SevenZipPath = approvedPlan.SevenZipPath,
                    ExtractedEntryCount = snap.CommittedCount,
                    OverwrittenEntryCount = snap.OverwrittenCount,
                    CommittedEntryPaths = snap.CommittedPaths,
                    IsUncertain = uncertain,
                    Backend = ArchiveExtractionBackend.SevenZip,
                    FailureKind = token.IsCancellationRequested
                        ? ArchiveExecutionFailureKind.Canceled
                        : ArchiveExecutionFailureKind.ExecutionFailed,
                    DiagnosticMessage = uncertain ? $"[Uncertain] {ex.Message}" : ex.Message
                };
            }
        }

        return new ArchiveExtractResult
        {
            Success = false,
            ErrorMessage = UiText.Format(
                string.IsNullOrWhiteSpace(approvedPlan.SevenZipPath)
                    ? "archive.sevenZipUnavailable.notConfigured"
                    : "archive.sevenZipUnavailable.configuredPathMissing",
                UiText.Get("archive.operation.extract")),
            DestinationDirectory = approvedPlan.DestinationRoot,
            SevenZipPath = approvedPlan.SevenZipPath
        };
    }

    internal static CommitPreparedResult PublishExtractedEntry(
        string preparedPath,
        VerifiedObjectStamp preparedIdentity,
        DestinationExpectation destination,
        CancellationToken token = default)
        => VerifiedFileSystemOperations.CommitPrepared(preparedPath, preparedIdentity, destination, token);

    internal static int PublishStagingEntries(
        string stagingRoot,
        string targetRoot,
        IReadOnlyDictionary<string, DestinationExpectation>? approvedExpectations,
        CancellationToken token,
        ArchiveExtractionProgressTracker? tracker = null)
    {
        string normalizedStaging = Path.GetFullPath(stagingRoot);
        string normalizedTarget = Path.GetFullPath(targetRoot);
        string targetRootWithSep = normalizedTarget.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        int committedCount = 0;
        var stack = new Stack<string>();
        stack.Push(normalizedStaging);
        while (stack.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            string currentDir = stack.Pop();
            string relDir = Path.GetRelativePath(normalizedStaging, currentDir);
            string destDir = relDir == "." ? normalizedTarget : Path.GetFullPath(Path.Combine(normalizedTarget, relDir));
            if (relDir != "." && !destDir.StartsWith(targetRootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"展開先ディレクトリが解凍先root外です: {relDir}");
            }
            if (ReparsePointHelper.Exists(destDir) && ReparsePointHelper.IsReparsePoint(destDir))
            {
                throw new InvalidOperationException($"展開先ディレクトリにreparse pointが含まれるため中止しました: {destDir}");
            }
            Directory.CreateDirectory(destDir);

            foreach (string file in Directory.EnumerateFiles(currentDir))
            {
                token.ThrowIfCancellationRequested();
                VerifiedObjectStamp preparedStamp = VerifiedFileSystemOperations.CaptureRequired(file);
                if (preparedStamp.IsReparsePoint)
                {
                    throw new InvalidOperationException($"展開結果に予期しないreparse fileが含まれるため中止しました: {file}");
                }

                string relFile = Path.GetRelativePath(normalizedStaging, file);
                string destFile = Path.GetFullPath(Path.Combine(normalizedTarget, relFile));
                if (!destFile.StartsWith(targetRootWithSep, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"展開先fileが解凍先root外です: {relFile}");
                }

                DestinationExpectation expectation;
                if (approvedExpectations != null)
                {
                    if (!approvedExpectations.TryGetValue(destFile, out DestinationExpectation approved))
                    {
                        throw new InvalidOperationException($"展開計画に含まれないentryのため確定を拒否しました: {relFile}");
                    }
                    expectation = approved;
                }
                else
                {
                    ObjectProbeResult destProbe = VerifiedFileSystemOperations.Probe(destFile);
                    if (destProbe.Presence == ObjectPresence.Unknown)
                    {
                        throw new IOException($"展開先fileの状態を確認できないため中止しました: {destFile}");
                    }
                    if (destProbe.Presence == ObjectPresence.Present)
                    {
                        throw new IOException($"未承認の既存fileを上書きできません: {destFile}");
                    }
                    expectation = DestinationExpectation.ExpectMissing(destFile);
                }

                CommitPreparedResult commit = PublishExtractedEntry(file, preparedStamp, expectation, token);
                if (commit.State == TransferItemExecutionState.Uncertain)
                {
                    tracker?.MarkUncertain();
                    throw new ExtractionCommitUncertainException(
                        commit.ErrorMessage ?? $"展開fileの確定状態が不明なため残存物を保持しました: {destFile}");
                }
                if (commit.State != TransferItemExecutionState.DestinationCommitted)
                {
                    throw new IOException(commit.ErrorMessage ?? $"展開fileの確定に失敗しました ({commit.State}): {destFile}");
                }
                tracker?.RecordCommitted(destFile, expectation.ExistingObject is not null);
                committedCount++;
            }

            foreach (string subDir in Directory.EnumerateDirectories(currentDir))
            {
                if (ReparsePointHelper.IsReparsePoint(subDir))
                {
                    throw new InvalidOperationException($"展開結果に予期しないreparse directoryが含まれるため中止しました: {subDir}");
                }
                stack.Push(subDir);
            }
        }

        return committedCount;
    }

    internal static void CleanupOwnedStagingDirectory(string stagingDir, VerifiedObjectStamp? expectedStagingRoot, bool preserveOnUncertain = false)
    {
        if (preserveOnUncertain)
        {
            LogService.Warn($"ArchiveExtractService: Preserving staging directory due to Uncertain commit state: {stagingDir}");
            return;
        }

        if (string.IsNullOrWhiteSpace(stagingDir) || expectedStagingRoot is not { } rootStamp)
        {
            return;
        }

        try
        {
            ObjectProbeResult probe = VerifiedFileSystemOperations.Probe(stagingDir);
            if (probe.Presence != ObjectPresence.Present
                || probe.Stamp is not { } actualRoot
                || !VerifiedFileSystemOperations.Matches(actualRoot, rootStamp, ObjectMatchMode.SameObject)
                || actualRoot.IsReparsePoint)
            {
                return;
            }

            FileOperationService.DeleteVerified(stagingDir, actualRoot, CancellationToken.None, ObjectMatchMode.SameObject);
        }
        catch
        {
            // Best-effort verified cleanup of our own staging directory.
        }
    }

    public static string ResolveDestinationDirectory(string baseDirectory, string archivePath, bool createArchiveRootDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            return string.Empty;
        }

        string normalizedBase = Path.GetFullPath(baseDirectory.Trim().Trim('"'));
        if (!createArchiveRootDirectory)
        {
            return EnsureSafeExtractDestinationDirectory(normalizedBase);
        }

        string archiveFolderName = Path.GetFileNameWithoutExtension(archivePath);
        if (string.IsNullOrWhiteSpace(archiveFolderName))
        {
            return normalizedBase;
        }

        string dest = Path.Combine(normalizedBase, archiveFolderName);
        return EnsureSafeExtractDestinationDirectory(dest);
    }

    public static string EnsureSafeExtractDestinationDirectory(string destinationDirectory)
    {
        if (string.IsNullOrWhiteSpace(destinationDirectory)) return destinationDirectory;

        if (Directory.Exists(destinationDirectory)) return destinationDirectory;
        if (!File.Exists(destinationDirectory)) return destinationDirectory;

        string parent = Path.GetDirectoryName(destinationDirectory) ?? "";
        string originalName = Path.GetFileName(destinationDirectory);

        string candidate = Path.Combine(parent, originalName + "_extracted");
        if (!File.Exists(candidate) && !Directory.Exists(candidate))
        {
            LogService.Info($"ArchiveExtractService: Collision detected with file '{destinationDirectory}'. Redirecting to '{candidate}'.");
            return candidate;
        }

        int i = 1;
        while (true)
        {
            candidate = Path.Combine(parent, $"{originalName}_extracted_{i}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                LogService.Info($"ArchiveExtractService: Collision detected with file '{destinationDirectory}'. Redirecting to '{candidate}'.");
                return candidate;
            }
            i++;
            if (i > 1000) break;
        }

        for (int attempt = 0; attempt < 32; attempt++)
        {
            candidate = Path.Combine(parent, $"{originalName}_extracted_{Guid.NewGuid():N}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                LogService.Info($"ArchiveExtractService: Collision detected with file '{destinationDirectory}'. Redirecting to '{candidate}'.");
                return candidate;
            }
        }

        throw new IOException($"Could not resolve a non-conflicting extraction directory for '{destinationDirectory}'.");
    }

    public static ArchiveExtractResult ExtractSelection(
        string? configuredSevenZipPath,
        ArchiveExtractRequest request,
        CancellationToken token = default,
        Action<string>? onOutputLine = null)
    {
        ArchiveExtractionPlan plan = PrepareExtraction(configuredSevenZipPath, request, token);
        return ExecuteExtraction(plan, token, onOutputLine);
    }
}
