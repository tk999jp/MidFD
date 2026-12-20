using System.ComponentModel;
using System.Collections.Immutable;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MidFD.Models;
using MidFD.Runtime;

namespace MidFD.Services;

internal readonly record struct TransferExecutionRequest(
    string SourcePath,
    string DestinationPath,
    bool IsMove,
    bool IsDirectory,
    bool Overwrite,
    ISet<string>? ExcludedReparsePaths = null,
    int ActionIndex = 0,
    TransferPathSnapshot? ExpectedDestinationSnapshot = null,
    IReadOnlyDictionary<string, long>? SourceFileManifest = null,
    TransferMoveCheckpoint? ResumeCheckpoint = null,
    IReadOnlyDictionary<string, string>? PreparedReparseDestinations = null,
    TransferFileSnapshot? ExpectedSourceIdentity = null);

internal readonly record struct TransferExecutionOutcome(
    bool Succeeded,
    FileOperationTransferUndoEvidence? DestinationEvidence = null,
    FileOperationTransferUndoEvidence? SourceEvidence = null,
    bool DestinationEvidenceCaptureAttempted = false,
    string? DestinationEvidenceCaptureError = null,
    bool SourceEvidenceCaptureAttempted = false,
    string? SourceEvidenceCaptureError = null,
    IReadOnlyList<TransferActionItemCheckpoint>? Items = null);

internal sealed class TransferExecutionPartialException : IOException
{
    public TransferExecutionPartialException(string message, Exception innerException, TransferExecutionOutcome outcome)
        : base(message, innerException) => Outcome = outcome;

    public TransferExecutionOutcome Outcome { get; }
}

internal sealed class TransferExecutionCanceledException : OperationCanceledException
{
    public TransferExecutionCanceledException(TransferExecutionOutcome outcome, CancellationToken token)
        : base("転送を中止しました。成立済みの項目結果は保持されています。", token) => Outcome = outcome;

    public TransferExecutionOutcome Outcome { get; }
}
internal readonly record struct TransferUndoEvidenceCaptureResult(
    FileOperationTransferUndoEvidence? Evidence,
    string? ErrorMessage);
internal readonly record struct TransferFilePercentProgress(string SourcePath, int Percent);

internal sealed class TransferPlanChangedException : IOException
{
    public TransferPlanChangedException(string message) : base(message) { }

    public TransferPlanChangedException(string message, Exception innerException) : base(message, innerException) { }
}

[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal delegate uint CopyProgressRoutine(
    long totalFileSize,
    long totalBytesTransferred,
    long streamSize,
    long streamBytesTransferred,
    uint streamNumber,
    uint callbackReason,
    IntPtr sourceFile,
    IntPtr destinationFile,
    IntPtr data);

internal enum TransferEngineKind
{
    Native
}

internal interface ITransferExecutionPort
{
    Task<TransferExecutionOutcome> ExecuteAsync(
        TransferExecutionRequest request,
        Action<string?> reportCurrentPath,
        Action<string> reportLog,
        Action<int, IReadOnlyDictionary<string, long>>? reportFileManifest,
        Action<string, long, long>? reportFileBytes,
        Action<TransferFilePercentProgress>? reportFilePercent,
        Action<TransferQueueProgressPhase>? reportPhase,
        Action<TransferMoveCheckpoint>? reportMoveCheckpoint,
        CancellationToken cancellationToken);
}

/// <summary>
/// Copy／MoveをWin32 native操作と項目単位処理で実行する共通port。
/// </summary>
internal sealed class TransferExecutionPort : ITransferExecutionPort
{
    private const int Win32ErrorFileExists = 80;
    private const int Win32ErrorAlreadyExists = 183;
    private readonly Func<string, bool, CancellationToken, FileOperationTransferUndoEvidence> _captureUndoEvidence;
    private readonly Func<string, bool, bool, TransferFileSnapshot?>? _captureIdentity;
    private readonly bool _usesDefaultEvidenceCapture;

    internal TransferExecutionPort(
        Func<string, bool, CancellationToken, FileOperationTransferUndoEvidence>? captureUndoEvidence = null,
        Func<string, bool, bool, TransferFileSnapshot?>? captureIdentity = null)
    {
        _usesDefaultEvidenceCapture = captureUndoEvidence is null;
        _captureUndoEvidence = captureUndoEvidence ?? CaptureTransferUndoEvidence;
        _captureIdentity = captureIdentity;
    }

    public async Task<TransferExecutionOutcome> ExecuteAsync(
        TransferExecutionRequest request,
        Action<string?> reportCurrentPath,
        Action<string> reportLog,
        Action<int, IReadOnlyDictionary<string, long>>? reportFileManifest,
        Action<string, long, long>? reportFileBytes,
        Action<TransferFilePercentProgress>? reportFilePercent,
        Action<TransferQueueProgressPhase>? reportPhase,
        Action<TransferMoveCheckpoint>? reportMoveCheckpoint,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.ResumeCheckpoint is { } resumeCheckpoint)
        {
            EnsureResumeCheckpointMatchesRequest(request, resumeCheckpoint);
        }
        if (request.ResumeCheckpoint is null || request.ResumeCheckpoint.ItemCheckpoints is not { Count: > 0 })
        {
            EnsureDestinationSnapshot(request);
        }
        try { reportPhase?.Invoke(TransferQueueProgressPhase.Preparing); }
        catch (Exception) { /* Progress presentation is advisory. */ }
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("通常転送はWindows Native APIを必要とします。");
        }

        var context = new TransferExecutionContext(
            this,
            request,
            reportCurrentPath,
            reportLog,
            reportFileManifest,
            reportFileBytes,
            reportFilePercent,
            reportPhase,
            reportMoveCheckpoint,
            cancellationToken);
        return await context.ExecuteAsync().ConfigureAwait(false);
    }

    private static void EnsureResumeCheckpointMatchesRequest(
        TransferExecutionRequest request,
        TransferMoveCheckpoint checkpoint)
    {
        string sourcePath = Path.GetFullPath(request.SourcePath);
        string destinationPath = Path.GetFullPath(request.DestinationPath);
        if (!string.Equals(Path.GetFullPath(checkpoint.SourcePath), sourcePath, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFullPath(checkpoint.DestinationPath), destinationPath, StringComparison.OrdinalIgnoreCase)
            || checkpoint.IsDirectory != request.IsDirectory)
        {
            throw new TransferPlanChangedException(
                $"resume checkpointのsource／destination／種別が現在の転送計画と一致しません。再確認してください: {request.SourcePath} → {request.DestinationPath}");
        }
    }

    private TransferUndoEvidenceCaptureResult TryCaptureUndoEvidence(
        string path,
        bool isDirectory,
        CancellationToken cancellationToken)
    {
        try
        {
            return new TransferUndoEvidenceCaptureResult(_captureUndoEvidence(path, isDirectory, cancellationToken), null);
        }
        catch (Exception ex)
        {
            return new TransferUndoEvidenceCaptureResult(null, ex.Message);
        }
    }


    private static void EnsureDestinationSnapshot(TransferExecutionRequest request)
    {
        if (request.ExpectedDestinationSnapshot is { } expected
            && TransferPathSnapshot.Capture(request.DestinationPath) != expected)
        {
            throw new TransferPlanChangedException($"確認後に移動先が変化しました。上書きせず、この項目を再確認してください: {request.DestinationPath}");
        }
    }

    internal static TransferEngineKind ResolveEngine(
        TransferExecutionRequest request,
        bool sourceIsLink,
        bool sameLocalVolume)
        => TransferEngineKind.Native;

    private sealed class TransferExecutionContext
    {
        private const int ErrorNotSameDevice = 17;
        private const int ErrorFileExists = 80;
        private const int ErrorAlreadyExists = 183;
        private const uint MoveFileReplaceExisting = 0x00000001;
        private readonly TransferExecutionPort _owner;
        private readonly TransferExecutionRequest _request;
        private readonly Action<string?> _reportCurrentPath;
        private readonly Action<string> _reportLog;
        private readonly Action<int, IReadOnlyDictionary<string, long>>? _reportFileManifest;
        private readonly Action<string, long, long>? _reportFileBytes;
        private readonly Action<TransferFilePercentProgress>? _reportFilePercent;
        private readonly Action<TransferQueueProgressPhase>? _reportPhase;
        private readonly Action<TransferMoveCheckpoint>? _reportCheckpoint;
        private readonly CancellationToken _token;
        private ImmutableDictionary<string, TransferActionItemCheckpoint> _items =
            ImmutableDictionary.Create<string, TransferActionItemCheckpoint>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> _actualFileSizes = new(StringComparer.OrdinalIgnoreCase);
        private readonly TransferMoveCheckpoint _rootCheckpoint;

        public TransferExecutionContext(
            TransferExecutionPort owner,
            TransferExecutionRequest request,
            Action<string?> reportCurrentPath,
            Action<string> reportLog,
            Action<int, IReadOnlyDictionary<string, long>>? reportFileManifest,
            Action<string, long, long>? reportFileBytes,
            Action<TransferFilePercentProgress>? reportFilePercent,
            Action<TransferQueueProgressPhase>? reportPhase,
            Action<TransferMoveCheckpoint>? reportCheckpoint,
            CancellationToken token)
        {
            _owner = owner;
            _request = request;
            _reportCurrentPath = reportCurrentPath;
            _reportLog = reportLog;
            _reportFileManifest = reportFileManifest;
            _reportFileBytes = reportFileBytes;
            _reportFilePercent = reportFilePercent;
            _reportPhase = reportPhase;
            _reportCheckpoint = reportCheckpoint;
            _token = token;
            _rootCheckpoint = request.ResumeCheckpoint ?? new TransferMoveCheckpoint(
                Path.GetFullPath(request.SourcePath),
                Path.GetFullPath(request.DestinationPath),
                request.IsDirectory,
                ItemCheckpoints: new Dictionary<string, TransferActionItemCheckpoint>(StringComparer.OrdinalIgnoreCase));
            _items = TransferCheckpointSnapshot.FreezeItems(_rootCheckpoint.ItemCheckpoints);
        }

        public async Task<TransferExecutionOutcome> ExecuteAsync()
        {
            try
            {
                EnsurePathsAreDistinct(_request.SourcePath, _request.DestinationPath, _request.IsDirectory);
                _token.ThrowIfCancellationRequested();
                bool hasResume = _items.Count > 0;
                bool sourceIsLink = ReparsePointHelper.Exists(_request.SourcePath)
                    && ReparsePointHelper.IsReparsePoint(_request.SourcePath);
                if (_request.IsMove && !hasResume && !AreKnownDifferentVolumes(_request.SourcePath, _request.DestinationPath))
                {
                    if (TryDirectMoveRoot())
                    {
                        return BuildOutcome(succeeded: true);
                    }
                }

                await ProcessPathAsync(_request.SourcePath, _request.DestinationPath, isRoot: true).ConfigureAwait(false);
                if (_items.Values.Any(item => item.State == TransferItemExecutionState.Skipped))
                {
                    throw new IOException("一部のlink処理をSkipしたため、項目単位の成立結果を保持しました。");
                }
                if (_actualFileSizes.Count > 0 && _reportFileManifest is not null)
                {
                    try
                    {
                        _reportFileManifest(_request.ActionIndex, new Dictionary<string, long>(_actualFileSizes, StringComparer.OrdinalIgnoreCase));
                    }
                    catch (Exception)
                    {
                        // Manifest publication is advisory and cannot fail a completed transfer.
                    }
                }
                return BuildOutcome(succeeded: true);
            }
            catch (OperationCanceledException)
            {
                throw new TransferExecutionCanceledException(BuildOutcome(succeeded: false), _token);
            }
            catch (TransferExecutionPartialException)
            {
                throw;
            }
            catch (Exception ex)
            {
                TransferExecutionOutcome outcome = BuildOutcome(succeeded: false);
                throw new TransferExecutionPartialException(ex.Message, ex, outcome);
            }
        }

        private bool TryDirectMoveRoot()
        {
            TransferActionItemCheckpoint? existing = FindItem(_request.SourcePath);
            if (existing?.State == TransferItemExecutionState.Completed)
            {
                VerifyDestinationIdentity(existing);
                return true;
            }

            EnsureRootDestinationSnapshot();
            bool destinationExisted = ReparsePointHelper.Exists(_request.DestinationPath);
            bool overwrite = _request.Overwrite
                && _request.ExpectedDestinationSnapshot?.Exists == true
                && destinationExisted;
            if (destinationExisted && !overwrite)
            {
                throw new TransferPlanChangedException($"確認後に移動先が作成されました。上書きせず再確認してください: {_request.DestinationPath}");
            }
            _token.ThrowIfCancellationRequested();
            NotifyPhase(TransferQueueProgressPhase.FinalizingMove);
            NotifyCurrentPath(_request.SourcePath);
            bool isReparsePoint = ReparsePointHelper.IsReparsePoint(_request.SourcePath);
            bool isDirectory = isReparsePoint ? ReparsePointHelper.IsDirectory(_request.SourcePath) : _request.IsDirectory;
            TransferPreparedLinkSnapshot? sourceLinkBeforeMove = null;
            string? sourceLinkCaptureError = null;
            if (isReparsePoint)
            {
                try
                {
                    sourceLinkBeforeMove = CapturePreparedLinkSnapshot(_request.SourcePath);
                }
                catch (Exception ex)
                {
                    sourceLinkCaptureError = ex.Message;
                }
            }
            TransferFileSnapshot? sourceIdentityBeforeMove = TryCaptureIdentity(
                _request.SourcePath,
                isDirectory,
                openReparsePoint: true);
            if (_request.ExpectedSourceIdentity is { } expectedRootBeforeMove
                && (sourceIdentityBeforeMove is null
                    || !SnapshotMatchesExpected(sourceIdentityBeforeMove.Value, expectedRootBeforeMove, isDirectory)))
            {
                throw new TransferPlanChangedException($"移動開始前に移動元identityが変化したか、確認できません: {_request.SourcePath}");
            }
            uint flags = overwrite ? MoveFileReplaceExisting : 0;
            if (!MoveFileExW(
                    ToExtendedWindowsPath(_request.SourcePath),
                    ToExtendedWindowsPath(_request.DestinationPath),
                    flags))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == ErrorNotSameDevice)
                {
                    return false;
                }
                if (error is ErrorFileExists or ErrorAlreadyExists)
                {
                    throw new TransferPlanChangedException(
                        $"MoveFileExWが既存destinationを拒否しました (Win32 {error})。上書き確認をやり直してください: {_request.DestinationPath}",
                        new Win32Exception(error));
                }
                throw new Win32Exception(error, $"MoveFileExWに失敗しました: {_request.SourcePath} → {_request.DestinationPath}");
            }

            TransferActionItemCheckpoint item = new(
                Path.GetFullPath(_request.SourcePath),
                Path.GetFullPath(_request.DestinationPath),
                isDirectory,
                IsReparsePoint: isReparsePoint,
                WasOverwritten: overwrite,
                State: TransferItemExecutionState.Completed,
                TransferredBytes: 0,
                DestinationIdentity: null,
                SourceIdentity: sourceIdentityBeforeMove,
                SourceLinkReparseTag: sourceLinkBeforeMove?.ReparseTag,
                SourceLinkTarget: sourceLinkBeforeMove?.LinkTarget,
                FailureMessage: null);
            item = RecordCheckpoint(item);

            TransferPreparedLinkSnapshot? destinationLink = null;
            string? destinationIdentityError = null;
            TransferFileSnapshot? destinationIdentity;
            if (isReparsePoint)
            {
                try
                {
                    destinationLink = CapturePreparedLinkSnapshot(_request.DestinationPath);
                    if (sourceLinkBeforeMove is { } sourceLink)
                    {
                        EnsureMatchingLinkSnapshots(sourceLink, destinationLink, _request.SourcePath, _request.DestinationPath);
                        if (!SnapshotMatchesExpected(destinationLink.FileSnapshot, sourceLink.FileSnapshot, isDirectory))
                        {
                            throw new IOException("MoveFileExW後のdestination link identityがsourceと一致しません。");
                        }
                    }
                    else
                    {
                        throw new IOException(sourceLinkCaptureError ?? "MoveFileExW前のsource link identityを確認できませんでした。");
                    }
                    destinationIdentity = destinationLink.FileSnapshot;
                }
                catch (Exception ex)
                {
                    destinationLink = null;
                    destinationIdentity = null;
                    destinationIdentityError = ex.Message;
                }
            }
            else
            {
                destinationIdentity = TryCaptureIdentity(_request.DestinationPath, isDirectory, openReparsePoint: true);
            }
            item = item with
            {
                DestinationIdentity = destinationIdentity,
                DestinationLinkReparseTag = destinationLink?.ReparseTag,
                DestinationLinkTarget = destinationLink?.LinkTarget,
            };
            SaveCheckpoint(item, requireAcceptedCheckpoint: _request.IsMove);

            bool destinationStillMatches = false;
            if (destinationIdentity is { } expectedDestination)
            {
                if (destinationLink is { } expectedLink)
                {
                    try
                    {
                        TransferPreparedLinkSnapshot currentLink = CapturePreparedLinkSnapshot(_request.DestinationPath);
                        destinationStillMatches = SnapshotMatchesExpected(currentLink.FileSnapshot, expectedDestination, isDirectory)
                            && currentLink.ReparseTag == expectedLink.ReparseTag
                            && currentLink.IsDirectory == expectedLink.IsDirectory
                            && string.Equals(currentLink.LinkTarget, expectedLink.LinkTarget, StringComparison.Ordinal);
                    }
                    catch (Exception ex)
                    {
                        destinationIdentityError = ex.Message;
                    }
                }
                else
                {
                    destinationStillMatches = TryCaptureIdentity(_request.DestinationPath, isDirectory, openReparsePoint: true) is { } currentDestination
                        && SnapshotMatchesExpected(currentDestination, expectedDestination, isDirectory)
                        && sourceIdentityBeforeMove is { } expectedSource
                        && SnapshotMatchesExpected(expectedDestination, expectedSource, isDirectory);
                }
            }
            TransferUndoEvidenceCaptureResult evidence;
            if (!destinationStillMatches || destinationIdentity is null)
            {
                evidence = new TransferUndoEvidenceCaptureResult(
                    null,
                    destinationIdentityError
                        ?? (destinationIdentity is null
                            ? "MoveFileExW成立後にdestination identityを取得できませんでした。Undo可否のみ制限されます。"
                            : "MoveFileExW成立後にdestinationが変更されました。Undo evidenceは取得しませんでした。"));
            }
            else if (isReparsePoint && destinationLink is { } knownLink)
            {
                evidence = CaptureLinkEvidence(knownLink);
            }
            else if (isDirectory)
            {
                evidence = _owner.TryCaptureUndoEvidence(_request.DestinationPath, isDirectory: true, _token);
                if (evidence.Evidence is { } directoryEvidence
                    && !UndoEvidenceMatchesRoot(directoryEvidence, destinationIdentity.Value, rootKey: "D:", isDirectory: true))
                {
                    evidence = new TransferUndoEvidenceCaptureResult(
                        null,
                        "MoveFileExW後のdirectory Undo evidenceがdestination root identityと一致しません。");
                }
            }
            else
            {
                evidence = TryCaptureRootEvidence(_request.DestinationPath, isDirectory, destinationIdentity, streams: null, identityWasCaptured: true);
            }
            item = item with
            {
                DestinationEvidence = evidence.Evidence,
                DestinationEvidenceCaptureAttempted = true,
                DestinationEvidenceCaptureError = evidence.ErrorMessage,
                FailureMessage = evidence.ErrorMessage
            };
            SaveCheckpoint(item, requireAcceptedCheckpoint: _request.IsMove);

            if (isDirectory && _request.SourceFileManifest is { Count: > 0 } manifest)
            {
                try
                {
                    _reportFileManifest?.Invoke(_request.ActionIndex, ToAbsoluteFileSizes(_request.SourcePath, true, manifest));
                }
                catch (Exception) { /* A completed move is not rolled back by presentation failure. */ }
            }

            return true;
        }

        private async Task ProcessPathAsync(string sourcePath, string destinationPath, bool isRoot)
        {
            _token.ThrowIfCancellationRequested();
            string fullSourcePath = Path.GetFullPath(sourcePath);
            string fullDestinationPath = Path.GetFullPath(destinationPath);
            TransferActionItemCheckpoint? prior = FindItem(fullSourcePath);
            if (prior is not null
                && (!string.Equals(Path.GetFullPath(prior.SourcePath), fullSourcePath, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(Path.GetFullPath(prior.DestinationPath), fullDestinationPath, StringComparison.OrdinalIgnoreCase)))
            {
                throw new TransferPlanChangedException(
                    $"checkpointのsource／destinationが現在の転送対象と一致しません。再確認してください: {sourcePath} → {destinationPath}");
            }
            if (prior?.State == TransferItemExecutionState.Completed)
            {
                VerifyCompletedDestination(prior);
                return;
            }
            if (_request.ExcludedReparsePaths?.Contains(fullSourcePath) == true)
            {
                if (_request.PreparedReparseDestinations?.TryGetValue(fullSourcePath, out string? preparedDestination) == true)
                {
                    if (!string.Equals(Path.GetFullPath(preparedDestination), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException($"準備済みlinkのdestinationが転送計画と一致しません: {sourcePath} → {preparedDestination}");
                    }
                    await ProcessPreparedLinkAsync(sourcePath, destinationPath, isRoot).ConfigureAwait(false);
                    return;
                }

                bool isPreparedLinkDirectory = ReparsePointHelper.Exists(sourcePath)
                    && ReparsePointHelper.IsReparsePoint(sourcePath)
                    && ReparsePointHelper.IsDirectory(sourcePath);
                var skipped = new TransferActionItemCheckpoint(
                    fullSourcePath,
                    Path.GetFullPath(destinationPath),
                    IsDirectory: isPreparedLinkDirectory,
                    IsReparsePoint: true,
                    WasOverwritten: false,
                    State: TransferItemExecutionState.Skipped,
                    FailureMessage: "準備linkの作成が成立していません。");
                SaveCheckpoint(skipped);
                return;
            }
            if (!ReparsePointHelper.Exists(sourcePath))
            {
                throw new FileNotFoundException("転送元が見つかりません。", sourcePath);
            }

            bool isReparsePoint = ReparsePointHelper.IsReparsePoint(sourcePath);
            bool isDirectory = isReparsePoint
                ? ReparsePointHelper.IsDirectory(sourcePath)
                : Directory.Exists(sourcePath);
            if (prior is not null
                && (prior.IsDirectory != isDirectory || prior.IsReparsePoint != isReparsePoint))
            {
                throw new TransferPlanChangedException(
                    $"checkpointのsource種別が現在の転送対象と一致しません。再確認してください: {sourcePath}");
            }
            if (isRoot && _request.IsDirectory != isDirectory && !isReparsePoint)
            {
                throw new IOException($"転送元の種類が計画時から変化しました: {sourcePath}");
            }
            bool isPreparedRoot = isRoot
                && _request.PreparedReparseDestinations?.ContainsKey(Path.GetFullPath(sourcePath)) == true;
            bool destinationAlreadyCommitted = prior?.State == TransferItemExecutionState.DestinationCommitted
                && (isDirectory || _request.IsMove);
            if (isRoot && !isPreparedRoot && !destinationAlreadyCommitted)
            {
                EnsureRootDestinationSnapshot();
            }

            if (isReparsePoint)
            {
                await ProcessLinkAsync(sourcePath, destinationPath, isDirectory, isRoot).ConfigureAwait(false);
            }
            else if (isDirectory)
            {
                await ProcessDirectoryAsync(sourcePath, destinationPath).ConfigureAwait(false);
            }
            else
            {
                await ProcessFileAsync(sourcePath, destinationPath, isRoot).ConfigureAwait(false);
            }
        }

        private Task ProcessPreparedLinkAsync(string sourcePath, string destinationPath, bool isRoot)
        {
            TransferActionItemCheckpoint? checkpoint = FindItem(sourcePath);
            if (checkpoint?.State == TransferItemExecutionState.Completed)
            {
                VerifyCompletedDestination(checkpoint);
                return Task.CompletedTask;
            }

            if (!ReparsePointHelper.Exists(destinationPath) || !ReparsePointHelper.IsReparsePoint(destinationPath))
            {
                throw new IOException($"準備済みlink destinationがありません: {sourcePath} → {destinationPath}");
            }

            if (_request.IsMove && checkpoint?.State == TransferItemExecutionState.DestinationCommitted)
            {
                FinalizeCommittedLinkMove(sourcePath, destinationPath, checkpoint);
                return Task.CompletedTask;
            }

            if (checkpoint is null)
            {
                bool wasOverwritten = isRoot
                    && _request.Overwrite
                    && _request.ExpectedDestinationSnapshot?.Exists == true;
                checkpoint = new TransferActionItemCheckpoint(
                    Path.GetFullPath(sourcePath),
                    Path.GetFullPath(destinationPath),
                    IsDirectory: ReparsePointHelper.IsDirectory(destinationPath),
                    IsReparsePoint: true,
                    WasOverwritten: wasOverwritten,
                    State: _request.IsMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Uncertain);
                // The helper already reported this prepared link as successful. Record that
                // before identity/tag/Evidence reads so a retry never invokes link creation.
                checkpoint = RecordCheckpoint(checkpoint);
            }

            if (!ReparsePointHelper.Exists(sourcePath) || !ReparsePointHelper.IsReparsePoint(sourcePath))
            {
                SaveCheckpoint(checkpoint!, requireAcceptedCheckpoint: _request.IsMove);
                throw new IOException($"準備済みlink sourceがありません: {sourcePath}");
            }

            try
            {
                TransferPreparedLinkSnapshot sourceLink = CapturePreparedLinkSnapshot(sourcePath);
                TransferPreparedLinkSnapshot destinationLink = CapturePreparedLinkSnapshot(destinationPath);
                EnsureMatchingLinkSnapshots(sourceLink, destinationLink, sourcePath, destinationPath);
                checkpoint = checkpoint! with
                {
                    IsDirectory = sourceLink.IsDirectory,
                    SourceIdentity = sourceLink.FileSnapshot,
                    DestinationIdentity = destinationLink.FileSnapshot,
                    SourceLinkReparseTag = sourceLink.ReparseTag,
                    SourceLinkTarget = sourceLink.LinkTarget,
                    DestinationLinkReparseTag = destinationLink.ReparseTag,
                    DestinationLinkTarget = destinationLink.LinkTarget,
                    State = _request.IsMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Completed
                };
                SaveCheckpoint(checkpoint, requireAcceptedCheckpoint: _request.IsMove);

                TransferPreparedLinkSnapshot currentSource = CapturePreparedLinkSnapshot(sourcePath);
                TransferPreparedLinkSnapshot currentDestination = CapturePreparedLinkSnapshot(destinationPath);
                if (!SnapshotMatchesExpected(currentSource.FileSnapshot, sourceLink.FileSnapshot, sourceLink.IsDirectory)
                    || currentSource.ReparseTag != sourceLink.ReparseTag
                    || !string.Equals(currentSource.LinkTarget, sourceLink.LinkTarget, StringComparison.Ordinal)
                    || !SnapshotMatchesExpected(currentDestination.FileSnapshot, destinationLink.FileSnapshot, destinationLink.IsDirectory)
                    || currentDestination.ReparseTag != destinationLink.ReparseTag
                    || !string.Equals(currentDestination.LinkTarget, destinationLink.LinkTarget, StringComparison.Ordinal))
                {
                    throw new IOException($"準備済みlinkのcheckpoint通知中にidentityが変化しました: {sourcePath} → {destinationPath}");
                }
                EnsureMatchingLinkSnapshots(currentSource, currentDestination, sourcePath, destinationPath);
                TransferUndoEvidenceCaptureResult destinationEvidence = CaptureLinkEvidence(currentDestination);
                TransferUndoEvidenceCaptureResult sourceEvidence = CaptureLinkEvidence(currentSource);
                checkpoint = checkpoint with
                {
                    DestinationEvidence = destinationEvidence.Evidence,
                    SourceEvidence = sourceEvidence.Evidence,
                    DestinationEvidenceCaptureAttempted = true,
                    SourceEvidenceCaptureAttempted = true,
                    DestinationEvidenceCaptureError = destinationEvidence.ErrorMessage,
                    SourceEvidenceCaptureError = sourceEvidence.ErrorMessage,
                    FailureMessage = destinationEvidence.ErrorMessage ?? sourceEvidence.ErrorMessage
                };
            }
            catch
            {
                SaveCheckpoint(checkpoint!, requireAcceptedCheckpoint: _request.IsMove);
                throw;
            }
            SaveCheckpoint(checkpoint, requireAcceptedCheckpoint: _request.IsMove);
            if (_request.IsMove)
            {
                _token.ThrowIfCancellationRequested();
                FinalizeCommittedLinkMove(sourcePath, destinationPath, checkpoint);
            }
            return Task.CompletedTask;
        }

        private async Task ProcessFileAsync(string sourcePath, string destinationPath, bool isRoot)
        {
            TransferActionItemCheckpoint? checkpoint = FindItem(sourcePath);
            if (checkpoint?.State == TransferItemExecutionState.Completed)
            {
                VerifyCompletedDestination(checkpoint);
                if (checkpoint.TransferredBytes > 0)
                {
                    _actualFileSizes[Path.GetFullPath(sourcePath)] = checkpoint.TransferredBytes;
                    try { _reportFileBytes?.Invoke(sourcePath, checkpoint.TransferredBytes, checkpoint.TransferredBytes); }
                    catch (Exception) { /* Progress presentation is advisory. */ }
                }
                return;
            }

            if (checkpoint?.State == TransferItemExecutionState.DestinationCommitted && _request.IsMove)
            {
                if (!ReparsePointHelper.Exists(sourcePath))
                {
                    VerifyCompletedDestination(checkpoint);
                    SaveCheckpoint(checkpoint with { State = TransferItemExecutionState.Completed, FailureMessage = null });
                    return;
                }
                if (checkpoint.SourceIdentity is not { } expectedSource
                    || checkpoint.SourceStreams is not { } expectedSourceStreams
                    || checkpoint.DestinationIdentity is null)
                {
                    throw new IOException($"destinationは成立済みですが、元削除に必要なcheckpoint情報が不足しているため再Copyせず移動元を保持しました: {sourcePath}");
                }

                TransferFileSnapshot? currentSourceIdentity = TryCaptureIdentity(sourcePath, isDirectory: false, openReparsePoint: false);
                if (currentSourceIdentity is null
                    || !SnapshotMatchesExpected(currentSourceIdentity.Value, expectedSource, isDirectory: false))
                {
                    throw new IOException($"destinationは成立済みですが移動元identityが一致しないため、元を保持しました: {sourcePath}");
                }
                VerifyDestinationIdentity(checkpoint);
                TransferFileStreamsSnapshot? currentDestinationStreams = TryCaptureFileStreams(destinationPath, out string? resumedDestinationStreamError);
                if (currentDestinationStreams is null
                    || !StreamSnapshotsMatch(expectedSourceStreams, currentDestinationStreams)
                    || checkpoint.DestinationStreams is { } expectedDestinationStreams
                        && !StreamSnapshotsMatch(expectedDestinationStreams, currentDestinationStreams))
                {
                    throw new IOException($"destinationは成立済みですがstream構成を確認できないため、移動元を保持しました: {destinationPath} — {resumedDestinationStreamError ?? "stream構成がcheckpoint後に変化しました。"}");
                }
                checkpoint = checkpoint with { DestinationStreams = currentDestinationStreams, FailureMessage = null };
                SaveCheckpoint(checkpoint, requireAcceptedCheckpoint: true);
                if (checkpoint.TransferredBytes > 0)
                {
                    _actualFileSizes[Path.GetFullPath(sourcePath)] = checkpoint.TransferredBytes;
                    try { _reportFileBytes?.Invoke(sourcePath, checkpoint.TransferredBytes, checkpoint.TransferredBytes); }
                    catch (Exception) { /* Progress presentation is advisory. */ }
                }
                DeleteSourceFile(sourcePath, expectedSource, expectedSourceStreams);
                SaveCheckpoint(checkpoint with { State = TransferItemExecutionState.Completed, FailureMessage = null });
                return;
            }

            if (isRoot)
            {
                EnsureRootDestinationSnapshot();
            }
            TransferFileSnapshot? sourceIdentity = checkpoint?.SourceIdentity
                ?? (isRoot ? _request.ExpectedSourceIdentity : null)
                ?? TryCaptureIdentity(sourcePath, isDirectory: false, openReparsePoint: false);
            if (isRoot && _request.ExpectedSourceIdentity is { } expectedRootSource)
            {
                TransferFileSnapshot? current = TryCaptureIdentity(sourcePath, isDirectory: false, openReparsePoint: false);
                if (current is null || !SnapshotMatchesExpected(current.Value, expectedRootSource, isDirectory: false))
                {
                    throw new TransferPlanChangedException($"移動開始前に移動元identityが変化したか、確認できません: {sourcePath}");
                }
                sourceIdentity = expectedRootSource;
            }
            if (checkpoint?.SourceIdentity is { } priorSourceIdentity)
            {
                TransferFileSnapshot? current = TryCaptureIdentity(sourcePath, isDirectory: false, openReparsePoint: false);
                if (current is null || !SnapshotMatchesExpected(current.Value, priorSourceIdentity, isDirectory: false))
                {
                    throw new IOException($"checkpoint後に移動元identityが変化したか、確認できません: {sourcePath}");
                }
                sourceIdentity = priorSourceIdentity;
            }
            TransferFileSnapshot sourceMetadata = sourceIdentity ?? CaptureFileSnapshot(sourcePath, isDirectory: false, requireIdentity: false);
            TransferFileStreamsSnapshot? sourceStreams = checkpoint?.SourceStreams;
            string? sourceStreamError = null;
            if (_request.IsMove && sourceStreams is null)
            {
                sourceStreams = TryCaptureFileStreams(sourcePath, out sourceStreamError);
            }

            bool destinationExisted = ReparsePointHelper.Exists(destinationPath);
            bool wasOverwritten = isRoot
                && _request.Overwrite
                && _request.ExpectedDestinationSnapshot?.Exists == true
                && destinationExisted;
            if (destinationExisted && !wasOverwritten)
            {
                throw new TransferPlanChangedException($"移動先に同名項目が現れました。既存fileを保持し、上書き確認をやり直してください: {destinationPath}");
            }
            string? parent = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
            if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
            {
                throw new DirectoryNotFoundException($"移動先の親directoryがありません: {parent}");
            }

            NotifyCurrentPath(sourcePath);
            long sourceLength = sourceMetadata.Length;
            _actualFileSizes[Path.GetFullPath(sourcePath)] = sourceLength;
            try { _reportFileBytes?.Invoke(sourcePath, 0, sourceLength); }
            catch (Exception) { /* Progress presentation is advisory. */ }
            NotifyPhase(TransferQueueProgressPhase.Copying);
            string? tempFilePath = null;
            TransferFileSnapshot? tempFileIdentity = null;
            bool commitAttempted = false;
            try
            {
                if (wasOverwritten)
                {
                    tempFilePath = CreateSiblingTempPath(destinationPath);
                    await Task.Run(
                        () => CopyNativeFileWithProgress(sourcePath, tempFilePath, _reportFileBytes, _token, false),
                        CancellationToken.None).ConfigureAwait(false);

                    // P0-2 / P0-3: Capture owned temp identity and verify before commit.
                    tempFileIdentity = TryCaptureIdentity(tempFilePath, isDirectory: false, openReparsePoint: false);
                    if (tempFileIdentity is null)
                    {
                        throw new IOException($"一時fileのidentityを取得できないため、既存fileを保持して上書きを中止しました: {destinationPath}");
                    }

                    _token.ThrowIfCancellationRequested();

                    if (sourceIdentity is { } expectedSourceId)
                    {
                        TransferFileSnapshot? currentSourceIdentity = TryCaptureIdentity(sourcePath, isDirectory: false, openReparsePoint: false);
                        if (currentSourceIdentity is not { } actualSourceId || !SnapshotMatchesExpected(actualSourceId, expectedSourceId, isDirectory: false))
                        {
                            throw new TransferPlanChangedException($"転送元fileが変化したため、既存fileを保持して上書きを中止しました: {sourcePath}");
                        }
                    }

                    if (tempFileIdentity.Value.Length != sourceLength)
                    {
                        throw new IOException($"一時fileのサイズが転送元と一致しないため、既存fileを保持して上書きを中止しました: {destinationPath}");
                    }

                    // T2: Distinguish "no ADS" from "stream capture failed" before committing overwrite.
                    string? expectedStreamError = sourceStreamError;
                    TransferFileStreamsSnapshot? expectedTempStreams = sourceStreams;
                    if (expectedTempStreams is null)
                    {
                        expectedTempStreams = TryCaptureFileStreams(sourcePath, out expectedStreamError);
                    }
                    if (expectedTempStreams is not null)
                    {
                        TransferFileStreamsSnapshot? tempStreams = TryCaptureFileStreams(tempFilePath, out string? tempStreamError);
                        if (tempStreams is null || !StreamSnapshotsMatch(expectedTempStreams, tempStreams))
                        {
                            throw new IOException($"一時fileのADS/stream構成が転送元と一致しないため、既存fileを保持して上書きを中止しました ({tempStreamError ?? "mismatch"}): {destinationPath}");
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(expectedStreamError))
                    {
                        // Do not silently skip ADS verification when capture actually failed; allow only if source itself has no ADS support.
                        bool unsupportedFs = expectedStreamError.Contains("Win32 1)", StringComparison.Ordinal)
                            || expectedStreamError.Contains("Win32 50)", StringComparison.Ordinal)
                            || expectedStreamError.Contains("Win32 120)", StringComparison.Ordinal);
                        if (!unsupportedFs)
                        {
                            throw new IOException($"転送元のADS/stream情報を取得できず検証不能なため、既存fileを保持して上書きを中止しました ({expectedStreamError}): {destinationPath}");
                        }
                    }

                    // Re-verify expected destination snapshot immediately before committing replacement.
                    TransferPathSnapshot currentDestinationSnapshot = TransferPathSnapshot.Capture(destinationPath);
                    if (currentDestinationSnapshot != _request.ExpectedDestinationSnapshot)
                    {
                        throw new TransferPlanChangedException($"上書き確認後に既存fileが変化しました。既存fileを保持しました: {destinationPath}");
                    }

                    // D1-CANCEL: Final cancellation check immediately before formal commit API (no extra I/O after this check).
                    _token.ThrowIfCancellationRequested();

                    commitAttempted = true;
                    const uint MoveFileReplaceExisting = 0x1;
                    if (!MoveFileExW(tempFilePath, destinationPath, MoveFileReplaceExisting))
                    {
                        int error = Marshal.GetLastWin32Error();
                        throw new Win32Exception(error, $"上書き確定（MoveFileExW）に失敗しました (Win32 {error}): {destinationPath}");
                    }

                    // T3: Confirm formal destination matches the owned temp object identity after rename.
                    TransferFileSnapshot? committedIdentity = TryCaptureIdentity(destinationPath, isDirectory: false, openReparsePoint: false);
                    if (committedIdentity is not { } actualCommitted || !SnapshotMatchesExpected(actualCommitted, tempFileIdentity.Value, isDirectory: false))
                    {
                        throw new IOException($"上書き確定後に正式宛先のidentityが一時fileと一致しないため不確定状態として停止しました: {destinationPath}");
                    }

                    tempFilePath = null;
                    tempFileIdentity = null;
                }
                else
                {
                    await Task.Run(
                        () => CopyNativeFileWithProgress(sourcePath, destinationPath, _reportFileBytes, _token, false),
                        CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (TransferPlanChangedException)
            {
                TryDeleteOwnedTempPath(tempFilePath, tempFileIdentity, isDirectory: false, openReparsePoint: false);
                throw;
            }
            catch (Exception copyException)
            {
                if (wasOverwritten)
                {
                    if (!commitAttempted)
                    {
                        // Pre-commit failure/cancel: destination was not touched.
                        TryDeleteOwnedTempPath(tempFilePath, tempFileIdentity, isDirectory: false, openReparsePoint: false);
                        TransferActionItemCheckpoint failedPreCommit = new(
                            Path.GetFullPath(sourcePath),
                            Path.GetFullPath(destinationPath),
                            IsDirectory: false,
                            IsReparsePoint: false,
                            WasOverwritten: true,
                            State: TransferItemExecutionState.NotCompleted,
                            SourceIdentity: sourceIdentity,
                            DestinationIdentity: null,
                            SourceStreams: sourceStreams,
                            TransferredBytes: 0,
                            FailureMessage: copyException.Message);
                        SaveCheckpoint(failedPreCommit, requireAcceptedCheckpoint: false);
                        throw;
                    }

                    // Post-commit-attempt failure: inspect actual destination state before any cleanup.
                    TransferPathSnapshot actualDestinationSnapshot = TransferPathSnapshot.Capture(destinationPath);
                    TransferFileSnapshot? actualDestinationIdentity = TryCaptureIdentity(destinationPath, isDirectory: false, openReparsePoint: false);
                    bool tempStillMatches = tempFileIdentity is { } expectedTempId
                        && actualDestinationIdentity is { } actualDestId
                        && SnapshotMatchesExpected(actualDestId, expectedTempId, isDirectory: false);
                    if (tempStillMatches)
                    {
                        // Commit actually succeeded despite error return; do NOT retry copy or delete destination.
                        TransferActionItemCheckpoint committedAfterError = new(
                            Path.GetFullPath(sourcePath),
                            Path.GetFullPath(destinationPath),
                            IsDirectory: false,
                            IsReparsePoint: false,
                            WasOverwritten: true,
                            State: _request.IsMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Completed,
                            SourceIdentity: sourceIdentity,
                            DestinationIdentity: actualDestinationIdentity,
                            SourceStreams: sourceStreams,
                            TransferredBytes: sourceLength,
                            FailureMessage: copyException.Message);
                        RecordCheckpoint(committedAfterError);
                        throw;
                    }

                    bool oldDestinationIntact = actualDestinationSnapshot == _request.ExpectedDestinationSnapshot;
                    if (oldDestinationIntact)
                    {
                        TryDeleteOwnedTempPath(tempFilePath, tempFileIdentity, isDirectory: false, openReparsePoint: false);
                    }

                    TransferActionItemCheckpoint postCommitFailure = new(
                        Path.GetFullPath(sourcePath),
                        Path.GetFullPath(destinationPath),
                        IsDirectory: false,
                        IsReparsePoint: false,
                        WasOverwritten: true,
                        State: oldDestinationIntact ? TransferItemExecutionState.NotCompleted : TransferItemExecutionState.Uncertain,
                        SourceIdentity: sourceIdentity,
                        DestinationIdentity: actualDestinationIdentity,
                        SourceStreams: sourceStreams,
                        TransferredBytes: 0,
                        FailureMessage: copyException.Message);
                    SaveCheckpoint(postCommitFailure, requireAcceptedCheckpoint: _request.IsMove && !oldDestinationIntact);
                    throw;
                }

                TransferFileSnapshot? partialDestinationIdentity = TryCaptureIdentity(destinationPath, isDirectory: false, openReparsePoint: false);
                TransferActionItemCheckpoint failed = new(
                    Path.GetFullPath(sourcePath),
                    Path.GetFullPath(destinationPath),
                    IsDirectory: false,
                    IsReparsePoint: false,
                    WasOverwritten: false,
                    State: partialDestinationIdentity is null ? TransferItemExecutionState.NotCompleted : TransferItemExecutionState.Uncertain,
                    SourceIdentity: sourceIdentity,
                    DestinationIdentity: partialDestinationIdentity,
                    SourceStreams: sourceStreams,
                    TransferredBytes: partialDestinationIdentity?.Length ?? 0,
                    FailureMessage: copyException.Message);
                SaveCheckpoint(failed, requireAcceptedCheckpoint: _request.IsMove && partialDestinationIdentity is not null);
                throw;
            }

            TransferActionItemCheckpoint committed = new(
                Path.GetFullPath(sourcePath),
                Path.GetFullPath(destinationPath),
                IsDirectory: false,
                IsReparsePoint: false,
                WasOverwritten: wasOverwritten,
                State: _request.IsMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Completed,
                SourceIdentity: sourceIdentity,
                DestinationIdentity: null,
                SourceStreams: sourceStreams,
                TransferredBytes: sourceLength,
                DestinationEvidenceCaptureAttempted: false);
            committed = RecordCheckpoint(committed);

            TransferFileSnapshot? destinationIdentity = TryCaptureIdentity(destinationPath, isDirectory: false, openReparsePoint: false);
            TransferFileStreamsSnapshot? destinationStreams = TryCaptureFileStreams(destinationPath, out string? destinationStreamError);
            committed = committed with
            {
                DestinationIdentity = destinationIdentity,
                DestinationStreams = destinationStreams
            };
            SaveCheckpoint(committed, requireAcceptedCheckpoint: _request.IsMove);
            bool destinationStillMatches = destinationIdentity is { } expectedDestination
                && TryCaptureIdentity(destinationPath, isDirectory: false, openReparsePoint: false) is { } currentDestination
                && SnapshotMatchesExpected(currentDestination, expectedDestination, isDirectory: false);
            TransferUndoEvidenceCaptureResult destinationEvidence = destinationStillMatches && destinationIdentity is { } capturedDestination
                ? TryCaptureRootEvidence(
                    destinationPath,
                    isDirectory: false,
                    capturedDestination,
                    destinationStreams,
                    identityWasCaptured: true,
                    streamsWereCaptured: true)
                : new TransferUndoEvidenceCaptureResult(
                    null,
                    destinationIdentity is null
                        ? "Copy成立後にdestination identityを取得できませんでした。Undo可否のみ制限されます。"
                        : "Copy成立checkpointの通知中にdestinationが変更されました。Undo evidenceは取得しませんでした。");
            TransferUndoEvidenceCaptureResult sourceEvidence = new(null, null);
            bool sourceEvidenceAttempted = false;
            string? sourceEvidenceError = null;
            if (!_request.IsMove)
            {
                sourceEvidenceAttempted = true;
                TransferFileSnapshot? sourceAfterCopy = TryCaptureIdentity(sourcePath, isDirectory: false, openReparsePoint: false);
                TransferFileStreamsSnapshot? sourceStreamsAfterCopy = TryCaptureFileStreams(sourcePath, out sourceEvidenceError);
                if (sourceIdentity is null || sourceAfterCopy is null
                    || !SnapshotMatchesExpected(sourceAfterCopy.Value, sourceIdentity.Value, isDirectory: false))
                {
                    sourceEvidenceError ??= "Copy中にsource identityが変化したか、安定identityを取得できませんでした。";
                }
                else
                {
                    sourceEvidence = TryCaptureRootEvidence(
                        sourcePath,
                        isDirectory: false,
                        sourceAfterCopy,
                        sourceStreamsAfterCopy,
                        identityWasCaptured: true,
                        streamsWereCaptured: true);
                    sourceEvidenceError ??= sourceEvidence.ErrorMessage;
                }
            }
            bool streamsMatch = !_request.IsMove
                || sourceStreams is not null && destinationStreams is not null && StreamSnapshotsMatch(sourceStreams, destinationStreams);
            committed = committed with
            {
                DestinationEvidence = destinationEvidence.Evidence,
                SourceEvidence = sourceEvidence.Evidence,
                DestinationEvidenceCaptureAttempted = true,
                SourceEvidenceCaptureAttempted = sourceEvidenceAttempted,
                DestinationEvidenceCaptureError = destinationEvidence.ErrorMessage,
                SourceEvidenceCaptureError = sourceEvidenceError,
                FailureMessage = destinationEvidence.ErrorMessage
                    ?? sourceEvidenceError
                    ?? destinationStreamError
                    ?? sourceStreamError
                    ?? (streamsMatch ? null : "転送後のalternate stream構成が元fileと一致しません。")
            };
            SaveCheckpoint(committed, requireAcceptedCheckpoint: _request.IsMove);
            if (_request.IsMove && (!streamsMatch
                || sourceIdentity is null
                || sourceStreams is null
                || destinationIdentity is null
                || destinationStreams is null))
            {
                throw new IOException($"destination Copyは成立しましたが、元削除に必要なidentity／alternate streamを確認できず移動元を保持しました: {sourcePath} — {committed.FailureMessage ?? "必要な情報がありません。"}");
            }
            if (_request.IsMove)
            {
                try
                {
                    _token.ThrowIfCancellationRequested();
                    VerifyDestinationIdentity(committed);
                    TransferFileStreamsSnapshot? currentDestinationStreams = TryCaptureFileStreams(destinationPath, out destinationStreamError);
                    if (currentDestinationStreams is null || !StreamSnapshotsMatch(destinationStreams!, currentDestinationStreams))
                    {
                        throw new IOException($"転送確定後に移動先のstreamが変化したか確認できず、移動元を保持しました: {destinationPath} — {destinationStreamError}");
                    }
                    DeleteSourceFile(sourcePath, sourceIdentity!.Value, sourceStreams!);
                }
                catch (Exception finalizationException)
                {
                    TransferUndoEvidenceCaptureResult partialSourceEvidence = TryCaptureUnchangedSourceEvidence(
                        sourcePath,
                        sourceIdentity!.Value,
                        sourceStreams!);
                    committed = committed with
                    {
                        SourceEvidence = partialSourceEvidence.Evidence,
                        SourceEvidenceCaptureAttempted = true,
                        SourceEvidenceCaptureError = partialSourceEvidence.ErrorMessage,
                        FailureMessage = finalizationException.Message
                            + (partialSourceEvidence.ErrorMessage is null ? string.Empty : $"; source Undo Evidence: {partialSourceEvidence.ErrorMessage}")
                    };
                    SaveCheckpoint(committed, requireAcceptedCheckpoint: true);
                    throw;
                }
                SaveCheckpoint(committed with { State = TransferItemExecutionState.Completed, FailureMessage = destinationEvidence.ErrorMessage });
            }
            else
            {
                SaveCheckpoint(committed with { FailureMessage = destinationEvidence.ErrorMessage });
            }
        }

        private async Task ProcessDirectoryAsync(string sourcePath, string destinationPath)
        {
            TransferActionItemCheckpoint? checkpoint = FindItem(sourcePath);
            if (checkpoint?.State == TransferItemExecutionState.Completed)
            {
                VerifyCompletedDestination(checkpoint);
                return;
            }

            bool isRoot = string.Equals(
                Path.GetFullPath(sourcePath),
                Path.GetFullPath(_request.SourcePath),
                StringComparison.OrdinalIgnoreCase);
            TransferFileSnapshot? sourceIdentity = checkpoint?.SourceIdentity
                ?? (isRoot ? _request.ExpectedSourceIdentity : null)
                ?? TryCaptureIdentity(sourcePath, isDirectory: true, openReparsePoint: false);
            if (isRoot && _request.ExpectedSourceIdentity is { } expectedRootDir)
            {
                TransferFileSnapshot? currentRootDir = TryCaptureIdentity(sourcePath, isDirectory: true, openReparsePoint: false);
                if (currentRootDir is null || !SnapshotMatchesExpected(currentRootDir.Value, expectedRootDir, isDirectory: true))
                {
                    throw new TransferPlanChangedException($"移動開始前にdirectory identityが変化したか、確認できません: {sourcePath}");
                }
                sourceIdentity = expectedRootDir;
            }
            if (checkpoint?.SourceIdentity is { } expectedSource
                && (TryCaptureIdentity(sourcePath, isDirectory: true, openReparsePoint: false) is not { } currentSource
                    || !SnapshotMatchesExpected(currentSource, expectedSource, isDirectory: true)))
            {
                throw new IOException($"移動元directory identityがcheckpoint後に変化しました: {sourcePath}");
            }

            bool destinationExists = ReparsePointHelper.Exists(destinationPath);
            bool created = checkpoint?.CreatedDestinationDirectory == true;
            bool createdThisAttempt = false;
            if (!destinationExists)
            {
                if (checkpoint is { State: TransferItemExecutionState.DestinationCommitted } && created)
                {
                    throw new IOException($"checkpointに記録したdestination directoryが見つかりません: {destinationPath}");
                }
                if (ReparsePointHelper.Exists(destinationPath))
                {
                    throw new IOException($"移動先directoryに同名項目があります: {destinationPath}");
                }
                Directory.CreateDirectory(destinationPath);
                created = true;
                createdThisAttempt = true;
                checkpoint = new TransferActionItemCheckpoint(
                    Path.GetFullPath(sourcePath),
                    Path.GetFullPath(destinationPath),
                    IsDirectory: true,
                    IsReparsePoint: false,
                    WasOverwritten: false,
                    State: TransferItemExecutionState.DestinationCommitted,
                    SourceIdentity: sourceIdentity,
                    CreatedDestinationDirectory: true);
                checkpoint = RecordCheckpoint(checkpoint);
            }
            else if (!created && checkpoint is null)
            {
                throw new IOException($"移動先directoryは計画後に作成されています。Merge確認が必要です: {destinationPath}");
            }

            TransferFileSnapshot? destinationIdentity = checkpoint?.DestinationIdentity;
            bool destinationIdentityKnownBeforeChildren = destinationIdentity is not null;
            string? destinationIdentityError = null;
            if (checkpoint?.DestinationIdentity is { } expectedDestination)
            {
                TransferFileSnapshot? currentDestination = TryCaptureIdentity(destinationPath, isDirectory: true, openReparsePoint: false);
                if (currentDestination is null || !SnapshotMatchesExpected(currentDestination.Value, expectedDestination, isDirectory: true))
                {
                    throw new IOException($"転送先directory identityがcheckpoint後に変化したか確認できません: {destinationPath}");
                }
                destinationIdentity = currentDestination;
            }
            else if (created)
            {
                if (!createdThisAttempt)
                {
                    throw new IOException($"destination directory作成済みですが作成時identityがありません。再利用せず保留しました: {destinationPath}");
                }
                destinationIdentity = TryCaptureIdentity(destinationPath, isDirectory: true, openReparsePoint: false);
                if (destinationIdentity is null)
                {
                    destinationIdentityError = $"destination directory作成後のidentityを取得できず、Undo evidenceを記録できません: {destinationPath}";
                }
                else
                {
                    destinationIdentityKnownBeforeChildren = true;
                }
                checkpoint = checkpoint! with
                {
                    DestinationIdentity = destinationIdentity,
                    DestinationEvidenceCaptureAttempted = destinationIdentity is null,
                    DestinationEvidenceCaptureError = destinationIdentityError
                };
                SaveCheckpoint(checkpoint, requireAcceptedCheckpoint: _request.IsMove);
            }
            else if (checkpoint is not null && !createdThisAttempt && destinationIdentity is null)
            {
                throw new IOException($"checkpoint済みdestination directoryのidentityがなく、同じdirectoryと確認できないため保留しました: {destinationPath}");
            }
            else
            {
                destinationIdentity = TryCaptureIdentity(destinationPath, isDirectory: true, openReparsePoint: false);
                if (destinationIdentity is null)
                {
                    destinationIdentityError = $"転送先directory identityを取得できず、Undo evidenceを記録できません: {destinationPath}";
                }
                else
                {
                    destinationIdentityKnownBeforeChildren = true;
                }
            }

            TransferUndoEvidenceCaptureResult directoryEvidence = new(null, null);
            TransferActionItemCheckpoint directoryCheckpoint = checkpoint is null
                ? new TransferActionItemCheckpoint(
                    Path.GetFullPath(sourcePath),
                    Path.GetFullPath(destinationPath),
                    IsDirectory: true,
                    IsReparsePoint: false,
                    WasOverwritten: false,
                    State: TransferItemExecutionState.DestinationCommitted,
                    SourceIdentity: sourceIdentity,
                    DestinationIdentity: destinationIdentity,
                    CreatedDestinationDirectory: created)
                : checkpoint with { SourceIdentity = sourceIdentity, DestinationIdentity = destinationIdentity };
            if (destinationIdentityError is not null)
            {
                directoryCheckpoint = directoryCheckpoint with
                {
                    DestinationEvidenceCaptureAttempted = true,
                    DestinationEvidenceCaptureError = destinationIdentityError,
                    FailureMessage = destinationIdentityError
                };
            }
            SaveCheckpoint(directoryCheckpoint, requireAcceptedCheckpoint: _request.IsMove);

            DirectoryInfo sourceInfo = new(sourcePath);
            DateTime creationTimeUtc = sourceInfo.CreationTimeUtc;
            DateTime lastAccessTimeUtc = sourceInfo.LastAccessTimeUtc;
            DateTime lastWriteTimeUtc = sourceInfo.LastWriteTimeUtc;
            FileAttributes sourceAttributes = sourceInfo.Attributes;
            var entries = Directory.EnumerateFileSystemEntries(sourcePath).ToArray();
            foreach (string entry in entries)
            {
                _token.ThrowIfCancellationRequested();
                string childDestination = Path.Combine(destinationPath, Path.GetFileName(entry));
                await ProcessPathAsync(entry, childDestination, isRoot: false).ConfigureAwait(false);
            }

            ApplyDirectoryMetadata(destinationPath, creationTimeUtc, lastAccessTimeUtc, lastWriteTimeUtc, sourceAttributes);
            TransferFileSnapshot? finalDestinationIdentity = TryCaptureIdentity(destinationPath, isDirectory: true, openReparsePoint: false);
            if (finalDestinationIdentity is null)
            {
                string error = $"destination directoryの最終identityを取得できず、Undo evidenceを記録できません: {destinationPath}";
                TransferActionItemCheckpoint finalIdentityUnavailable = directoryCheckpoint with
                {
                    State = _request.IsMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Completed,
                    DestinationIdentity = destinationIdentityKnownBeforeChildren ? destinationIdentity : null,
                    DestinationEvidence = null,
                    DestinationEvidenceCaptureAttempted = true,
                    DestinationEvidenceCaptureError = error,
                    FailureMessage = _request.IsMove ? error : null
                };
                SaveCheckpoint(finalIdentityUnavailable, requireAcceptedCheckpoint: _request.IsMove);
                if (_request.IsMove)
                {
                    throw new IOException($"destination directoryは成立しましたが、最終identityを確認できないためsource directoryを保持しました: {destinationPath}");
                }
                return;
            }
            if (!destinationIdentityKnownBeforeChildren)
            {
                string error = destinationIdentityError
                    ?? $"destination directoryの開始時identityを確認できず、Undo evidenceを記録できません: {destinationPath}";
                TransferActionItemCheckpoint startIdentityUnavailable = directoryCheckpoint with
                {
                    State = _request.IsMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Completed,
                    DestinationIdentity = null,
                    DestinationEvidence = null,
                    DestinationEvidenceCaptureAttempted = true,
                    DestinationEvidenceCaptureError = error,
                    FailureMessage = _request.IsMove ? error : null
                };
                SaveCheckpoint(startIdentityUnavailable, requireAcceptedCheckpoint: _request.IsMove);
                if (_request.IsMove)
                {
                    throw new IOException($"destination directoryの開始時identityを確認できずsource directoryを保持しました: {destinationPath}");
                }
                return;
            }
            if (destinationIdentity is { } expectedRoot
                && !SnapshotMatchesExpected(finalDestinationIdentity.Value, expectedRoot, isDirectory: true))
            {
                string error = $"destination directory identityが転送中に変化したため、Undo evidenceとsource削除を保留しました: {destinationPath}";
                TransferActionItemCheckpoint changedIdentity = directoryCheckpoint with
                {
                    State = _request.IsMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Uncertain,
                    DestinationIdentity = expectedRoot,
                    DestinationEvidence = null,
                    DestinationEvidenceCaptureAttempted = true,
                    DestinationEvidenceCaptureError = error,
                    FailureMessage = error
                };
                SaveCheckpoint(changedIdentity, requireAcceptedCheckpoint: _request.IsMove);
                throw new IOException(error);
            }
            destinationIdentity = finalDestinationIdentity;
            directoryEvidence = created
                ? TryCaptureRootEvidence(destinationPath, isDirectory: true)
                : new TransferUndoEvidenceCaptureResult(null, null);
            directoryCheckpoint = directoryCheckpoint with
            {
                DestinationIdentity = destinationIdentity,
                DestinationEvidence = directoryEvidence.Evidence,
                DestinationEvidenceCaptureAttempted = created,
                DestinationEvidenceCaptureError = directoryEvidence.ErrorMessage
            };
            SaveCheckpoint(directoryCheckpoint, requireAcceptedCheckpoint: _request.IsMove);
            if (_request.IsMove)
            {
                VerifyDestinationIdentity(directoryCheckpoint);
                if (Directory.EnumerateFileSystemEntries(sourcePath).Any())
                {
                    throw new IOException($"未転送または外部追加itemが残っているためsource directoryを保持しました: {sourcePath}");
                }
                _token.ThrowIfCancellationRequested();
                if (sourceIdentity is null)
                {
                    throw new IOException($"destinationは成立済みですが、移動元directory identityを取得できず元を保持しました: {sourcePath}");
                }
                DeleteSourceDirectory(sourcePath, sourceIdentity.Value);
                var removed = new TransferActionItemCheckpoint(
                    Path.GetFullPath(sourcePath),
                    Path.GetFullPath(destinationPath),
                    IsDirectory: true,
                    IsReparsePoint: false,
                    WasOverwritten: false,
                    State: TransferItemExecutionState.Completed,
                    SourceIdentity: sourceIdentity,
                    DestinationIdentity: destinationIdentity,
                    CreatedDestinationDirectory: created,
                    RemovedSourceDirectory: true,
                    DestinationEvidence: directoryEvidence.Evidence,
                    DestinationEvidenceCaptureError: directoryEvidence.ErrorMessage);
                SaveCheckpoint(removed);
            }
            else
            {
                SaveCheckpoint(directoryCheckpoint with { State = TransferItemExecutionState.Completed });
            }
        }

        private async Task ProcessLinkAsync(string sourcePath, string destinationPath, bool isDirectory, bool isRoot)
        {
            TransferActionItemCheckpoint? checkpoint = FindItem(sourcePath);
            if (checkpoint?.State == TransferItemExecutionState.Completed)
            {
                VerifyCompletedDestination(checkpoint);
                return;
            }

            if (checkpoint?.State == TransferItemExecutionState.DestinationCommitted && _request.IsMove)
            {
                FinalizeCommittedLinkMove(sourcePath, destinationPath, checkpoint);
                return;
            }

            TransferPreparedLinkSnapshot sourceLink = CapturePreparedLinkSnapshot(sourcePath);
            if (isRoot && _request.ExpectedSourceIdentity is { } expectedRootLinkSource
                && !SnapshotMatchesExpected(sourceLink.FileSnapshot, expectedRootLinkSource, isDirectory))
            {
                throw new TransferPlanChangedException($"移動開始前にlink identityが変化したため中止しました: {sourcePath}");
            }
            if (isRoot)
            {
                EnsureRootDestinationSnapshot();
            }
            bool destinationExists = ReparsePointHelper.Exists(destinationPath);
            bool overwrite = isRoot
                && _request.Overwrite
                && _request.ExpectedDestinationSnapshot?.Exists == true
                && destinationExists;
            if (destinationExists && !overwrite)
            {
                throw new TransferPlanChangedException($"転送先に同名linkがあります。既存linkを保持し、衝突確認をやり直してください: {destinationPath}");
            }
            NotifyCurrentPath(sourcePath);
            if (overwrite)
            {
                if (TransferPathSnapshot.Capture(destinationPath) != _request.ExpectedDestinationSnapshot)
                {
                    throw new TransferPlanChangedException($"上書き確認後に既存linkが変化しました。既存linkを保持しました: {destinationPath}");
                }

                string tempLinkPath = CreateSiblingTempPath(destinationPath);
                TransferFileSnapshot? tempLinkIdentity = null;
                bool tempLinkCommitted = false;
                bool linkCommitAttempted = false;
                try
                {
                    FileOperationService.CopyLinkObjectForTag(sourceLink.ReparseTag, sourcePath, tempLinkPath);
                    TransferPreparedLinkSnapshot tempLinkSnapshot = CapturePreparedLinkSnapshot(tempLinkPath);
                    tempLinkIdentity = tempLinkSnapshot.FileSnapshot;
                    EnsureMatchingLinkSnapshots(sourceLink, tempLinkSnapshot, sourcePath, tempLinkPath);

                    _token.ThrowIfCancellationRequested();

                    if (TransferPathSnapshot.Capture(destinationPath) != _request.ExpectedDestinationSnapshot)
                    {
                        throw new TransferPlanChangedException($"上書き確認後に既存linkが変化しました。既存linkを保持しました: {destinationPath}");
                    }

                    if (isDirectory)
                    {
                        throw new IOException($"ディレクトリlinkの安全な原子置換はこの環境ではサポートされないため、既存linkを保持して上書きを中止しました: {destinationPath}");
                    }

                    // D1-CANCEL: Final cancellation check immediately before formal commit API (no extra I/O after this check).
                    _token.ThrowIfCancellationRequested();

                    linkCommitAttempted = true;
                    const uint MoveFileReplaceExisting = 0x1;
                    if (!MoveFileExW(tempLinkPath, destinationPath, MoveFileReplaceExisting))
                    {
                        int error = Marshal.GetLastWin32Error();
                        throw new Win32Exception(error, $"linkの上書き置換に失敗しました。既存linkを保持しました (Win32 {error}): {destinationPath}");
                    }

                    TransferPreparedLinkSnapshot committedLink = CapturePreparedLinkSnapshot(destinationPath);
                    if (!SnapshotMatchesExpected(committedLink.FileSnapshot, tempLinkIdentity.Value, isDirectory)
                        || committedLink.ReparseTag != sourceLink.ReparseTag
                        || !string.Equals(committedLink.LinkTarget, sourceLink.LinkTarget, StringComparison.Ordinal))
                    {
                        throw new IOException($"link上書き確定後のidentity/tag/targetが一時linkと一致しないため不確定状態として停止しました: {destinationPath}");
                    }

                    tempLinkCommitted = true;
                }
                catch (Exception linkException)
                {
                    if (linkCommitAttempted)
                    {
                        TransferPathSnapshot actualDstSnap = TransferPathSnapshot.Capture(destinationPath);
                        TransferFileSnapshot? actualDstId = TryCaptureIdentity(destinationPath, isDirectory, openReparsePoint: true);
                        TransferPreparedLinkSnapshot? actualDstLink = null;
                        try { actualDstLink = CapturePreparedLinkSnapshot(destinationPath); } catch { /* leave null -> Uncertain */ }
                        bool tempMatchesDst = tempLinkIdentity is { } expectedTempLink
                            && actualDstId is { } actualDstVal
                            && actualDstLink is not null
                            && SnapshotMatchesExpected(actualDstVal, expectedTempLink, isDirectory)
                            && actualDstLink.ReparseTag == sourceLink.ReparseTag
                            && string.Equals(actualDstLink.LinkTarget, sourceLink.LinkTarget, StringComparison.Ordinal);
                        if (tempMatchesDst)
                        {
                            var committedLinkAfterError = new TransferActionItemCheckpoint(
                                Path.GetFullPath(sourcePath),
                                Path.GetFullPath(destinationPath),
                                isDirectory,
                                IsReparsePoint: true,
                                WasOverwritten: true,
                                State: _request.IsMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Completed,
                                SourceIdentity: sourceLink.FileSnapshot,
                                DestinationIdentity: actualDstId,
                                SourceLinkReparseTag: sourceLink.ReparseTag,
                                SourceLinkTarget: sourceLink.LinkTarget,
                                FailureMessage: linkException.Message);
                            RecordCheckpoint(committedLinkAfterError);
                            tempLinkCommitted = true;
                            throw;
                        }

                        bool oldLinkIntact = actualDstSnap == _request.ExpectedDestinationSnapshot;
                        if (oldLinkIntact && tempLinkIdentity is not null)
                        {
                            TryDeleteOwnedTempPath(tempLinkPath, tempLinkIdentity, isDirectory, openReparsePoint: true);
                        }

                        var linkPostCommitFailure = new TransferActionItemCheckpoint(
                            Path.GetFullPath(sourcePath),
                            Path.GetFullPath(destinationPath),
                            isDirectory,
                            IsReparsePoint: true,
                            WasOverwritten: true,
                            State: oldLinkIntact ? TransferItemExecutionState.NotCompleted : TransferItemExecutionState.Uncertain,
                            SourceIdentity: sourceLink.FileSnapshot,
                            DestinationIdentity: actualDstId,
                            SourceLinkReparseTag: sourceLink.ReparseTag,
                            SourceLinkTarget: sourceLink.LinkTarget,
                            FailureMessage: linkException.Message);
                        SaveCheckpoint(linkPostCommitFailure, requireAcceptedCheckpoint: _request.IsMove && !oldLinkIntact);
                        tempLinkCommitted = !oldLinkIntact;
                    }
                    throw;
                }
                finally
                {
                    if (!tempLinkCommitted && !linkCommitAttempted && tempLinkIdentity is not null)
                    {
                        TryDeleteOwnedTempPath(tempLinkPath, tempLinkIdentity, isDirectory, openReparsePoint: true);
                    }
                }
            }
            else
            {
                FileOperationService.CopyLinkObjectForTag(sourceLink.ReparseTag, sourcePath, destinationPath);
            }

            var committed = new TransferActionItemCheckpoint(
                Path.GetFullPath(sourcePath),
                Path.GetFullPath(destinationPath),
                isDirectory,
                IsReparsePoint: true,
                WasOverwritten: overwrite,
                State: _request.IsMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Completed,
                SourceIdentity: sourceLink.FileSnapshot,
                SourceLinkReparseTag: sourceLink.ReparseTag,
                SourceLinkTarget: sourceLink.LinkTarget);
            committed = RecordCheckpoint(committed);

            try
            {
                TransferPreparedLinkSnapshot destinationLink = CapturePreparedLinkSnapshot(destinationPath);
                EnsureMatchingLinkSnapshots(sourceLink, destinationLink, sourcePath, destinationPath);
                committed = committed with
                {
                    DestinationIdentity = destinationLink.FileSnapshot,
                    DestinationLinkReparseTag = destinationLink.ReparseTag,
                    DestinationLinkTarget = destinationLink.LinkTarget
                };
                SaveCheckpoint(committed, requireAcceptedCheckpoint: _request.IsMove);

                TransferPreparedLinkSnapshot currentSource = CapturePreparedLinkSnapshot(sourcePath);
                TransferPreparedLinkSnapshot currentDestination = CapturePreparedLinkSnapshot(destinationPath);
                if (!SnapshotMatchesExpected(currentSource.FileSnapshot, sourceLink.FileSnapshot, isDirectory)
                    || currentSource.ReparseTag != sourceLink.ReparseTag
                    || !string.Equals(currentSource.LinkTarget, sourceLink.LinkTarget, StringComparison.Ordinal)
                    || !SnapshotMatchesExpected(currentDestination.FileSnapshot, destinationLink.FileSnapshot, isDirectory)
                    || currentDestination.ReparseTag != destinationLink.ReparseTag
                    || !string.Equals(currentDestination.LinkTarget, destinationLink.LinkTarget, StringComparison.Ordinal))
                {
                    throw new IOException($"linkのcheckpoint通知中にidentityが変化しました: {sourcePath} → {destinationPath}");
                }
                EnsureMatchingLinkSnapshots(currentSource, currentDestination, sourcePath, destinationPath);
                TransferUndoEvidenceCaptureResult destinationEvidence = CaptureLinkEvidence(currentDestination);
                TransferUndoEvidenceCaptureResult sourceEvidence = CaptureLinkEvidence(currentSource);
                committed = committed with
                {
                    DestinationEvidence = destinationEvidence.Evidence,
                    SourceEvidence = sourceEvidence.Evidence,
                    DestinationEvidenceCaptureAttempted = true,
                    SourceEvidenceCaptureAttempted = true,
                    DestinationEvidenceCaptureError = destinationEvidence.ErrorMessage,
                    SourceEvidenceCaptureError = sourceEvidence.ErrorMessage,
                    FailureMessage = destinationEvidence.ErrorMessage ?? sourceEvidence.ErrorMessage
                };
            }
            catch
            {
                SaveCheckpoint(committed, requireAcceptedCheckpoint: _request.IsMove);
                throw;
            }
            SaveCheckpoint(committed, requireAcceptedCheckpoint: _request.IsMove);
            if (_request.IsMove)
            {
                _token.ThrowIfCancellationRequested();
                DeleteVerifiedPath(sourcePath, sourceLink.FileSnapshot, isDirectory, openReparsePoint: true);
                SaveCheckpoint(committed with { State = TransferItemExecutionState.Completed });
            }
            await Task.CompletedTask.ConfigureAwait(false);
        }

        private void FinalizeCommittedLinkMove(
            string sourcePath,
            string destinationPath,
            TransferActionItemCheckpoint checkpoint)
        {
            if (checkpoint.SourceIdentity is not { } expectedSource
                || checkpoint.DestinationIdentity is not { } expectedDestination
                || checkpoint.SourceLinkReparseTag is not { } sourceTag
                || checkpoint.DestinationLinkReparseTag is not { } destinationTag
                || checkpoint.SourceLinkTarget is not { } sourceTarget
                || checkpoint.DestinationLinkTarget is not { } destinationTarget)
            {
                throw new IOException($"destination linkは成立済みですが、再試行時の同一性確認情報が不足するため元linkを保持しました: {sourcePath}");
            }

            if (!ReparsePointHelper.Exists(destinationPath))
            {
                throw new IOException($"destination linkが見つからず元linkを保持しました: {destinationPath}");
            }
            TransferPreparedLinkSnapshot currentDestination = CapturePreparedLinkSnapshot(destinationPath);
            if (!SnapshotMatchesExpected(currentDestination.FileSnapshot, expectedDestination, isDirectory: checkpoint.IsDirectory)
                || currentDestination.ReparseTag != destinationTag
                || !string.Equals(currentDestination.LinkTarget, destinationTarget, StringComparison.Ordinal)
                || destinationTag != sourceTag
                || !string.Equals(destinationTarget, sourceTarget, StringComparison.Ordinal))
            {
                throw new IOException($"destination linkがcheckpoint後に変更されたため元linkを保持しました: {destinationPath}");
            }

            if (!ReparsePointHelper.Exists(sourcePath))
            {
                SaveCheckpoint(checkpoint with { State = TransferItemExecutionState.Completed, FailureMessage = null });
                return;
            }
            TransferPreparedLinkSnapshot currentSource = CapturePreparedLinkSnapshot(sourcePath);
            if (!SnapshotMatchesExpected(currentSource.FileSnapshot, expectedSource, isDirectory: checkpoint.IsDirectory)
                || currentSource.ReparseTag != sourceTag
                || !string.Equals(currentSource.LinkTarget, sourceTarget, StringComparison.Ordinal))
            {
                throw new IOException($"移動元linkがcheckpoint後に変更されたため削除しませんでした: {sourcePath}");
            }

            _token.ThrowIfCancellationRequested();
            DeleteVerifiedPath(sourcePath, expectedSource, checkpoint.IsDirectory, openReparsePoint: true);
            SaveCheckpoint(checkpoint with { State = TransferItemExecutionState.Completed, FailureMessage = null });
        }

        private static void EnsureMatchingLinkSnapshots(
            TransferPreparedLinkSnapshot source,
            TransferPreparedLinkSnapshot destination,
            string sourcePath,
            string destinationPath)
        {
            if (source.ReparseTag != destination.ReparseTag
                || source.IsDirectory != destination.IsDirectory
                || !string.Equals(source.LinkTarget, destination.LinkTarget, StringComparison.Ordinal))
            {
                throw new IOException($"転送先linkの種類または参照先が一致しません: {sourcePath} → {destinationPath}");
            }
        }

        private static TransferUndoEvidenceCaptureResult CaptureLinkEvidence(TransferPreparedLinkSnapshot link)
            => new(
                new FileOperationTransferUndoEvidence(
                    [ToUndoObjectSnapshot("L:", link.FileSnapshot, link.IsDirectory, link.ReparseTag, link.LinkTarget)],
                    Array.Empty<FileOperationTransferUndoStreamSetSnapshot>()),
                null);

        private static bool UndoEvidenceMatchesRoot(
            FileOperationTransferUndoEvidence evidence,
            TransferFileSnapshot expected,
            string rootKey,
            bool isDirectory)
        {
            FileOperationTransferUndoObjectSnapshot? root = evidence.Objects.FirstOrDefault(
                item => string.Equals(item.RelativePath, rootKey, StringComparison.OrdinalIgnoreCase));
            if (root is null || root.IsDirectory != isDirectory || root.IsReparsePoint)
            {
                return false;
            }

            var actual = new TransferFileSnapshot(
                root.Length,
                root.CreationUtcTicks,
                root.LastWriteUtcTicks,
                root.Attributes,
                root.VolumeSerialNumber,
                root.FileIndex);
            return SnapshotMatchesExpected(actual, expected, isDirectory);
        }

        private bool TryDirectMoveRootFallback()
        {
            // The native call handles known-same and unknown volume pairs; only error 17 enters item copy.
            return false;
        }

        private bool AreKnownDifferentVolumes(string sourcePath, string destinationPath)
        {
            string? sourceVolume = TryGetVolumeName(sourcePath, sourceParentFallback: null, parentFallback: false);
            string? destinationVolume = TryGetVolumeName(destinationPath, parentFallback: true);
            return !string.IsNullOrWhiteSpace(sourceVolume)
                && !string.IsNullOrWhiteSpace(destinationVolume)
                && !string.Equals(sourceVolume, destinationVolume, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsActionRoot(string sourcePath)
            => string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(_request.SourcePath), StringComparison.OrdinalIgnoreCase);

        private void EnsureRootDestinationSnapshot()
        {
            if (_request.ExpectedDestinationSnapshot is { } expected
                && TransferPathSnapshot.Capture(_request.DestinationPath) != expected)
            {
                throw new TransferPlanChangedException($"確認後に移動先が変化しました。上書きせず再確認してください: {_request.DestinationPath}");
            }
            if (_request.Overwrite
                && _request.ExpectedDestinationSnapshot is null
                && ReparsePointHelper.Exists(_request.DestinationPath))
            {
                throw new TransferPlanChangedException($"上書き確認に使うdestination snapshotがありません。再確認してください: {_request.DestinationPath}");
            }
        }

        private TransferActionItemCheckpoint? FindItem(string sourcePath)
            => _items.TryGetValue(Path.GetFullPath(sourcePath), out TransferActionItemCheckpoint? item) ? item : null;

        private void NotifyCurrentPath(string? path)
        {
            try { _reportCurrentPath(path); }
            catch (Exception) { /* Presentation callbacks must not fail a transfer. */ }
        }

        private void NotifyPhase(TransferQueueProgressPhase phase)
        {
            try { _reportPhase?.Invoke(phase); }
            catch (Exception) { /* Presentation callbacks must not fail a transfer. */ }
        }

        private TransferUndoEvidenceCaptureResult TryCaptureRootEvidence(string path, bool isDirectory)
            => TryCaptureRootEvidence(path, isDirectory, identity: null, streams: null);

        private TransferUndoEvidenceCaptureResult TryCaptureRootEvidence(
            string path,
            bool isDirectory,
            TransferFileSnapshot? identity,
            TransferFileStreamsSnapshot? streams,
            bool identityWasCaptured = false,
            bool streamsWereCaptured = false)
        {
            try
            {
                if (isDirectory)
                {
                    return new TransferUndoEvidenceCaptureResult(
                        CaptureTransferUndoRootEvidence(path, isDirectory, CancellationToken.None),
                        null);
                }
                if (!_owner._usesDefaultEvidenceCapture)
                {
                    return _owner.TryCaptureUndoEvidence(path, isDirectory, CancellationToken.None);
                }

                string? streamError = null;
                if (!identityWasCaptured)
                {
                    identity = TryCaptureIdentity(path, isDirectory: false, openReparsePoint: false);
                }
                if (!streamsWereCaptured)
                {
                    streams = TryCaptureFileStreams(path, out streamError);
                }
                if (identity is null || streams is null)
                {
                    return new TransferUndoEvidenceCaptureResult(
                        null,
                        streamError ?? "file identityまたはalternate stream snapshotを取得できませんでした。");
                }
                return new TransferUndoEvidenceCaptureResult(CreateFileUndoEvidence(identity.Value, streams), null);
            }
            catch (Exception ex)
            {
                return new TransferUndoEvidenceCaptureResult(null, ex.Message);
            }
        }

        private TransferUndoEvidenceCaptureResult TryCaptureUnchangedSourceEvidence(
            string sourcePath,
            TransferFileSnapshot expectedIdentity,
            TransferFileStreamsSnapshot expectedStreams)
        {
            TransferFileSnapshot? currentIdentity = TryCaptureIdentity(sourcePath, isDirectory: false, openReparsePoint: false);
            if (currentIdentity is null || !SnapshotMatchesExpected(currentIdentity.Value, expectedIdentity, isDirectory: false))
            {
                return new TransferUndoEvidenceCaptureResult(null, "元file identityがCopy開始時から変化したか確認できません。");
            }

            TransferFileStreamsSnapshot? currentStreams = TryCaptureFileStreams(sourcePath, out string? error);
            if (currentStreams is null || !StreamSnapshotsMatch(expectedStreams, currentStreams))
            {
                return new TransferUndoEvidenceCaptureResult(null, error ?? "元fileのalternate stream構成がCopy開始時から変化しました。");
            }
            return TryCaptureRootEvidence(
                sourcePath,
                isDirectory: false,
                currentIdentity,
                currentStreams,
                identityWasCaptured: true,
                streamsWereCaptured: true);
        }

        private static TransferFileStreamsSnapshot? TryCaptureFileStreams(string path, out string? error)
        {
            try
            {
                error = null;
                return CaptureFileStreamSnapshots(path, isDirectory: false, cancellationToken: CancellationToken.None)["F:"];
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        private TransferActionItemCheckpoint RecordCheckpoint(TransferActionItemCheckpoint item)
        {
            item = TransferCheckpointSnapshot.FreezeItem(item);
            _items = _items.SetItem(Path.GetFullPath(item.SourcePath), item);
            return item;
        }

        private void SaveCheckpoint(TransferActionItemCheckpoint item, bool requireAcceptedCheckpoint = false)
        {
            item = RecordCheckpoint(item);
            TransferMoveCheckpoint updated = _rootCheckpoint with
            {
                ItemCheckpoints = _items,
            };
            try
            {
                _reportCheckpoint?.Invoke(updated);
            }
            catch when (!_request.IsMove && !requireAcceptedCheckpoint)
            {
                // Copy checkpoints are advisory; a presentation failure cannot turn a successful copy into failure.
                return;
            }
            if (requireAcceptedCheckpoint && _reportCheckpoint is null)
            {
                // Immediate operation checkpoints are held by the caller-local retry owner.
            }
        }

        private TransferExecutionOutcome BuildOutcome(bool succeeded)
        {
            IReadOnlyList<TransferActionItemCheckpoint> results = _items.Values.ToArray();
            TransferActionItemCheckpoint? root = FindItem(_request.SourcePath);
            return new TransferExecutionOutcome(
                succeeded,
                DestinationEvidence: root?.DestinationEvidence,
                SourceEvidence: root?.SourceEvidence,
                DestinationEvidenceCaptureAttempted: root?.DestinationEvidenceCaptureAttempted == true,
                DestinationEvidenceCaptureError: root?.DestinationEvidenceCaptureError ?? root?.FailureMessage,
                SourceEvidenceCaptureAttempted: root?.SourceEvidenceCaptureAttempted == true,
                SourceEvidenceCaptureError: root?.SourceEvidenceCaptureError,
                Items: results);
        }

        private void VerifyDestinationIdentity(TransferActionItemCheckpoint checkpoint)
        {
            if (!ReparsePointHelper.Exists(checkpoint.DestinationPath)
                || checkpoint.DestinationIdentity is not { } expected)
            {
                throw new IOException($"checkpointに記録されたdestinationが確認できません: {checkpoint.DestinationPath}");
            }
            TransferFileSnapshot actual = CaptureFileSnapshot(
                checkpoint.DestinationPath,
                checkpoint.IsDirectory,
                requireIdentity: true);
            if (!SnapshotMatchesExpected(actual, expected, checkpoint.IsDirectory))
            {
                throw new IOException($"checkpoint後にdestinationが変更されています: {checkpoint.DestinationPath}");
            }
        }

        private void VerifyCompletedDestination(TransferActionItemCheckpoint checkpoint)
        {
            if (checkpoint.IsReparsePoint)
            {
                TransferPreparedLinkSnapshot link = CapturePreparedLinkSnapshot(checkpoint.DestinationPath);
                if (checkpoint.DestinationIdentity is { } expectedLinkIdentity
                    && !SnapshotMatchesExpected(link.FileSnapshot, expectedLinkIdentity, checkpoint.IsDirectory)
                    || checkpoint.DestinationLinkReparseTag is { } expectedTag && link.ReparseTag != expectedTag
                    || checkpoint.DestinationLinkTarget is { } expectedTarget
                        && !string.Equals(link.LinkTarget, expectedTarget, StringComparison.Ordinal))
                {
                    throw new IOException($"転送成立済みdestination linkがcheckpoint後に変更されています。再生成は行いません: {checkpoint.DestinationPath}");
                }
                return;
            }
            if (checkpoint.DestinationIdentity is { } expected)
            {
                VerifyDestinationIdentity(checkpoint);
                return;
            }
            if (!ReparsePointHelper.Exists(checkpoint.DestinationPath))
            {
                throw new IOException($"転送成立済みですがdestination identityを記録できず、現在destinationも確認できません。再転送は行いません: {checkpoint.DestinationPath}");
            }
            bool actualIsLink = ReparsePointHelper.IsReparsePoint(checkpoint.DestinationPath);
            bool actualIsDirectory = actualIsLink
                ? ReparsePointHelper.IsDirectory(checkpoint.DestinationPath)
                : Directory.Exists(checkpoint.DestinationPath);
            if (actualIsDirectory != checkpoint.IsDirectory || actualIsLink != checkpoint.IsReparsePoint)
            {
                throw new IOException($"転送成立済みdestinationの種別が変化しています。再転送は行いません: {checkpoint.DestinationPath}");
            }
        }

        private TransferFileSnapshot? TryCaptureIdentity(string path, bool isDirectory, bool openReparsePoint)
        {
            if (_owner._captureIdentity is { } captureIdentity)
            {
                try
                {
                    return captureIdentity(path, isDirectory, openReparsePoint);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    return null;
                }
            }

            return TryCaptureIdentityCore(path, isDirectory, openReparsePoint);
        }

        private static TransferFileSnapshot? TryCaptureIdentityCore(string path, bool isDirectory, bool openReparsePoint)
        {
            try
            {
                if (!ReparsePointHelper.Exists(path)) return null;
                if (openReparsePoint)
                {
                    using SafeFileHandle handle = OpenPathHandle(
                        ToExtendedWindowsPath(path),
                        FileReadAttributes,
                        FileShareRead | FileShareWrite | FileShareDelete,
                        isDirectory,
                        openReparsePoint: true);
                    return GetHandleSnapshot(handle, isDirectory);
                }
                return CaptureFileSnapshot(path, isDirectory, requireIdentity: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }

        private static void EnsurePathsAreDistinct(string source, string destination, bool sourceIsDirectory)
        {
            string fullSource = Path.GetFullPath(source);
            string fullDestination = Path.GetFullPath(destination);
            if (string.Equals(fullSource, fullDestination, StringComparison.OrdinalIgnoreCase)
                || sourceIsDirectory && FileOperationService.IsSameOrDescendantPath(fullSource, fullDestination))
            {
                throw new IOException($"sourceとdestinationの関係が無効です: {source} → {destination}");
            }
        }

        private static void VerifyLinkTarget(string path, TransferPreparedLinkSnapshot expected)
        {
            TransferPreparedLinkSnapshot actual = CapturePreparedLinkSnapshot(path);
            if (actual.ReparseTag != expected.ReparseTag
                || actual.IsDirectory != expected.IsDirectory
                || !string.Equals(actual.LinkTarget, expected.LinkTarget, StringComparison.Ordinal))
            {
                throw new IOException($"転送先linkの状態がcheckpoint後に変化しました: {path}");
            }
        }

        private static void DeleteSourceFile(
            string sourcePath,
            TransferFileSnapshot expectedSource,
            TransferFileStreamsSnapshot expectedStreams)
        {
            TransferFileStreamsSnapshot currentStreams = CaptureFileStreamSnapshots(sourcePath, isDirectory: false, cancellationToken: CancellationToken.None)["F:"];
            if (!StreamSnapshotsMatch(expectedStreams, currentStreams))
            {
                throw new IOException($"移動元のalternate stream構成が変化したため保持しました: {sourcePath}");
            }
            DeleteVerifiedPath(sourcePath, expectedSource, isDirectory: false, openReparsePoint: false);
            if (File.Exists(sourcePath))
            {
                TransferFileSnapshot after = CaptureFileSnapshot(sourcePath, isDirectory: false, requireIdentity: true);
                if (after.VolumeSerialNumber == expectedSource.VolumeSerialNumber && after.FileIndex == expectedSource.FileIndex)
                {
                    throw new IOException($"移動元fileの削除成立を確認できません: {sourcePath}");
                }
            }
        }

        private static void DeleteSourceDirectory(string sourcePath, TransferFileSnapshot expectedSource)
        {
            using SafeFileHandle handle = OpenPathHandle(
                ToExtendedWindowsPath(sourcePath),
                DeleteAccess | FileReadAttributes,
                FileShareRead,
                isDirectory: true,
                openReparsePoint: false);
            TransferFileSnapshot actual = GetHandleSnapshot(handle, isDirectory: true);
            if (!SnapshotMatchesExpected(actual, expectedSource, isDirectory: true))
            {
                throw new IOException($"移動元directory identityが変化したため削除を保留しました: {sourcePath}");
            }
            if (Directory.EnumerateFileSystemEntries(sourcePath).Any())
            {
                throw new IOException($"directoryに未処理entryがあるため削除しません: {sourcePath}");
            }
            MarkHandleForDeletion(handle, sourcePath);
        }

        private static string CreateSiblingTempPath(string destinationPath)
        {
            string fullDestination = Path.GetFullPath(destinationPath);
            string parent = Path.GetDirectoryName(fullDestination)
                ?? throw new DirectoryNotFoundException($"一時objectの親directoryを取得できません: {fullDestination}");
            for (int attempt = 0; attempt < 32; attempt++)
            {
                string candidate = Path.Combine(parent, $".midfd-tmp-{Guid.NewGuid():N}");
                if (!ReparsePointHelper.Exists(candidate) && !File.Exists(candidate) && !Directory.Exists(candidate))
                {
                    return candidate;
                }
            }

            throw new IOException($"一時object用の競合しない名前を生成できません: {fullDestination}");
        }

        private static void TryDeleteOwnedTempPath(
            string? tempPath,
            TransferFileSnapshot? expectedIdentity,
            bool isDirectory,
            bool openReparsePoint)
            => VerifiedFileSystemOperations.TryDeleteOwnedTempPath(tempPath, expectedIdentity, isDirectory, openReparsePoint);

        private static void DeleteVerifiedPath(
            string path,
            TransferFileSnapshot expected,
            bool isDirectory,
            bool openReparsePoint)
            => VerifiedFileSystemOperations.DeleteVerifiedPath(path, expected, isDirectory, openReparsePoint);

        private static void ApplyDirectoryMetadata(
            string destination,
            DateTime creationTimeUtc,
            DateTime lastAccessTimeUtc,
            DateTime lastWriteTimeUtc,
            FileAttributes sourceAttributes)
        {
            Directory.SetCreationTimeUtc(destination, creationTimeUtc);
            Directory.SetLastAccessTimeUtc(destination, lastAccessTimeUtc);
            Directory.SetLastWriteTimeUtc(destination, lastWriteTimeUtc);
            File.SetAttributes(destination, sourceAttributes & ~FileAttributes.ReparsePoint);
        }
    }

    internal static bool HaveSameLocalVolume(string sourcePath, string destinationPath, bool sourceIsLink = false)
    {
        if (!OperatingSystem.IsWindows() || IsUncPath(sourcePath) || IsUncPath(destinationPath))
        {
            return false;
        }

        string? sourceFallback = sourceIsLink ? Path.GetDirectoryName(Path.GetFullPath(sourcePath)) : null;
        string? sourceVolume = TryGetVolumeName(sourcePath, sourceFallback);
        string? destinationVolume = TryGetVolumeName(destinationPath, parentFallback: true);
        return !string.IsNullOrWhiteSpace(sourceVolume)
            && string.Equals(sourceVolume, destinationVolume, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsUncPath(string path)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            fullPath = path;
        }

        return fullPath.StartsWith(@"\\", StringComparison.Ordinal)
            && !fullPath.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryGetVolumeName(
        string path,
        string? sourceParentFallback = null,
        bool parentFallback = false)
    {
        string fullPath = Path.GetFullPath(path);
        string probePath = sourceParentFallback
            ?? (parentFallback && !ReparsePointHelper.Exists(fullPath)
                ? Path.GetDirectoryName(fullPath) ?? fullPath
                : fullPath);
        var volumePath = new StringBuilder(1024);
        if (!GetVolumePathNameW(Path.GetFullPath(probePath), volumePath, (uint)volumePath.Capacity))
        {
            return null;
        }

        var volumeName = new StringBuilder(1024);
        return GetVolumeNameForVolumeMountPointW(volumePath.ToString(), volumeName, (uint)volumeName.Capacity)
            ? volumeName.ToString()
            : null;
    }

    private static void CopyNativeFileWithProgress(
        string sourcePath,
        string destinationPath,
        Action<string, long, long>? reportFileBytes,
        CancellationToken cancellationToken,
        bool overwrite = false)
    {
        CopyProgressRoutine callback = (totalFileSize, totalBytesTransferred, _, _, _, reason, _, _, _) =>
        {
            if (reason != 0)
            {
                return 0;
            }
            if (cancellationToken.IsCancellationRequested)
            {
                return 1;
            }
            try
            {
                reportFileBytes?.Invoke(sourcePath, totalBytesTransferred, totalFileSize);
            }
            catch (Exception)
            {
                // Progress presentation is advisory and cannot reverse a native copy.
            }
            return 0;
        };

        bool cancel = false;
        bool copied = CopyFileExW(
            ToExtendedWindowsPath(sourcePath),
            ToExtendedWindowsPath(destinationPath),
            callback,
            IntPtr.Zero,
            ref cancel,
            overwrite ? 0u : CopyFileFailIfExists);
        if (copied)
        {
            return;
        }

        int error = Marshal.GetLastWin32Error();
        if (error is Win32ErrorFileExists or Win32ErrorAlreadyExists)
        {
            throw new TransferPlanChangedException(
                $"CopyFileExWが既存destinationを拒否しました (Win32 {error})。既存項目を保持し、上書き確認をやり直してください: {destinationPath}",
                new Win32Exception(error));
        }
        if (cancellationToken.IsCancellationRequested || error == ErrorRequestAborted)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        throw new Win32Exception(error, $"Native転送に失敗しました: {sourcePath}");
    }

    private const uint CopyFileFailIfExists = 0x00000001;
    private const int ErrorRequestAborted = 1235;

    private static string ToExtendedWindowsPath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.Length < 248)
        {
            return fullPath;
        }
        return fullPath.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + fullPath[2..]
            : @"\\?\" + fullPath;
    }


    internal static IReadOnlyDictionary<string, long> ToAbsoluteFileSizes(
        string rootPath,
        bool isDirectory,
        IReadOnlyDictionary<string, long> manifest)
    {
        var fileSizes = new SortedDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach ((string entry, long length) in manifest)
        {
            if (!entry.StartsWith("F:", StringComparison.OrdinalIgnoreCase) || length < 0)
            {
                continue;
            }
            string file = isDirectory
                ? Path.Combine(rootPath, entry[2..])
                : rootPath;
            fileSizes[Path.GetFullPath(file)] = length;
        }
        return fileSizes;
    }

    private static void ReportManifestFileSizes(
        string rootPath,
        bool isDirectory,
        IReadOnlyDictionary<string, long> manifest,
        Action<IReadOnlyDictionary<string, long>>? reportFileManifest)
    {
        if (reportFileManifest is not null)
        {
            reportFileManifest(ToAbsoluteFileSizes(rootPath, isDirectory, manifest));
        }
    }

    internal static IReadOnlyDictionary<string, long> CaptureFileManifest(
        string rootPath,
        bool isDirectory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new SortedDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (!isDirectory)
        {
            if (!File.Exists(rootPath) || ReparsePointHelper.IsReparsePoint(rootPath))
            {
                throw new IOException($"検査対象ファイルがありません、またはリンクです: {rootPath}");
            }
            result.Add("F:", new FileInfo(rootPath).Length);
            return result;
        }

        if (!Directory.Exists(rootPath) || ReparsePointHelper.IsReparsePoint(rootPath))
        {
            throw new IOException($"検査対象フォルダーがありません、またはリンクです: {rootPath}");
        }

        var stack = new Stack<string>();
        stack.Push(rootPath);
        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = stack.Pop();
            foreach (string directory in Directory.EnumerateDirectories(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReparsePointHelper.IsReparsePoint(directory))
                {
                    throw new IOException($"転送中にリンクが検出されました: {directory}");
                }
                string relative = Path.GetRelativePath(rootPath, directory).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                result.Add($"D:{relative}", -1);
                stack.Push(directory);
            }
            foreach (string file in Directory.EnumerateFiles(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReparsePointHelper.IsReparsePoint(file))
                {
                    throw new IOException($"転送中にリンクが検出されました: {file}");
                }
                string relative = Path.GetRelativePath(rootPath, file).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                result.Add($"F:{relative}", new FileInfo(file).Length);
            }
        }

        return result;
    }

    internal static IReadOnlyDictionary<string, TransferFileSnapshot> CaptureFileSnapshots(
        string rootPath,
        bool isDirectory,
        bool requireIdentity = false,
        ISet<string>? excludedReparsePaths = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new SortedDictionary<string, TransferFileSnapshot>(StringComparer.OrdinalIgnoreCase);
        if (!isDirectory)
        {
            if (!File.Exists(rootPath) || ReparsePointHelper.IsReparsePoint(rootPath))
            {
                throw new IOException($"検査対象ファイルがありません、またはリンクです: {rootPath}");
            }

            result.Add("F:", CaptureFileSnapshot(rootPath, isDirectory: false, requireIdentity));
            return result;
        }

        if (!Directory.Exists(rootPath) || ReparsePointHelper.IsReparsePoint(rootPath))
        {
            throw new IOException($"検査対象フォルダーがありません、またはリンクです: {rootPath}");
        }

        string fullRoot = Path.GetFullPath(rootPath);
        result.Add("D:", CaptureFileSnapshot(fullRoot, isDirectory: true, requireIdentity));
        var stack = new Stack<string>();
        stack.Push(fullRoot);
        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = stack.Pop();
            foreach (string directory in Directory.EnumerateDirectories(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReparsePointHelper.IsReparsePoint(directory))
                {
                    if (excludedReparsePaths?.Contains(Path.GetFullPath(directory)) == true)
                    {
                        continue;
                    }
                    throw new IOException($"転送中にリンクが検出されました: {directory}");
                }
                string relative = Path.GetRelativePath(fullRoot, directory).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                result.Add($"D:{relative}", CaptureFileSnapshot(directory, isDirectory: true, requireIdentity));
                stack.Push(directory);
            }
            foreach (string file in Directory.EnumerateFiles(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReparsePointHelper.IsReparsePoint(file))
                {
                    if (excludedReparsePaths?.Contains(Path.GetFullPath(file)) == true)
                    {
                        continue;
                    }
                    throw new IOException($"転送中にリンクが検出されました: {file}");
                }
                string relative = Path.GetRelativePath(fullRoot, file).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                result.Add($"F:{relative}", CaptureFileSnapshot(file, isDirectory: false, requireIdentity));
            }
        }

        return result;
    }

    internal static FileOperationTransferUndoEvidence CaptureTransferUndoEvidence(
        string rootPath,
        bool isDirectory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string fullRoot = Path.GetFullPath(rootPath);
        if (!ReparsePointHelper.Exists(fullRoot))
        {
            throw new IOException($"Undo対象がありません: {fullRoot}");
        }

        var objects = new List<FileOperationTransferUndoObjectSnapshot>();
        var streams = new List<FileOperationTransferUndoStreamSetSnapshot>();
        if (ReparsePointHelper.IsReparsePoint(fullRoot))
        {
            if (isDirectory != ReparsePointHelper.IsDirectory(fullRoot))
            {
                throw new IOException($"Undo対象の種類が変わりました: {fullRoot}");
            }

            TransferPreparedLinkSnapshot link = CapturePreparedLinkSnapshot(fullRoot);
            objects.Add(ToUndoObjectSnapshot("L:", link.FileSnapshot, link.IsDirectory, link.ReparseTag, link.LinkTarget));
            return new FileOperationTransferUndoEvidence(objects, streams);
        }

        HashSet<string> reparsePaths = CollectTransferUndoReparsePoints(fullRoot, isDirectory, cancellationToken);
        IReadOnlyDictionary<string, TransferFileSnapshot> fileSnapshots = CaptureFileSnapshots(
            fullRoot,
            isDirectory,
            requireIdentity: true,
            excludedReparsePaths: reparsePaths,
            cancellationToken);
        foreach ((string relativePath, TransferFileSnapshot snapshot) in fileSnapshots)
        {
            bool entryIsDirectory = relativePath.StartsWith("D:", StringComparison.OrdinalIgnoreCase);
            objects.Add(ToUndoObjectSnapshot(relativePath, snapshot, entryIsDirectory, 0, string.Empty));
        }

        IReadOnlyDictionary<string, TransferFileStreamsSnapshot> streamSnapshots = CaptureFileStreamSnapshots(
            fullRoot,
            isDirectory,
            reparsePaths,
            cancellationToken);
        foreach ((string relativePath, TransferFileStreamsSnapshot snapshot) in streamSnapshots)
        {
            streams.Add(new FileOperationTransferUndoStreamSetSnapshot(
                relativePath,
                snapshot.EnumerationSupported,
                snapshot.AlternateStreams
                    .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(pair => new FileOperationTransferUndoStreamSnapshot(pair.Key, pair.Value))
                    .ToArray()));
        }

        foreach (string reparsePath in reparsePaths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relative = Path.GetRelativePath(fullRoot, reparsePath)
                .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
            TransferPreparedLinkSnapshot link = CapturePreparedLinkSnapshot(reparsePath);
            objects.Add(ToUndoObjectSnapshot($"L:{relative}", link.FileSnapshot, link.IsDirectory, link.ReparseTag, link.LinkTarget));
        }

        objects.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.RelativePath, right.RelativePath));
        streams.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.RelativePath, right.RelativePath));
        return new FileOperationTransferUndoEvidence(objects, streams);
    }

    internal static FileOperationTransferUndoEvidence CaptureTransferUndoRootEvidence(
        string path,
        bool isDirectory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string fullPath = Path.GetFullPath(path);
        if (!ReparsePointHelper.Exists(fullPath))
        {
            throw new IOException($"Undo対象がありません: {fullPath}");
        }
        if (ReparsePointHelper.IsReparsePoint(fullPath))
        {
            TransferPreparedLinkSnapshot link = CapturePreparedLinkSnapshot(fullPath);
            return new FileOperationTransferUndoEvidence(
                [ToUndoObjectSnapshot("L:", link.FileSnapshot, link.IsDirectory, link.ReparseTag, link.LinkTarget)],
                Array.Empty<FileOperationTransferUndoStreamSetSnapshot>());
        }

        TransferFileSnapshot root = CaptureFileSnapshot(fullPath, isDirectory, requireIdentity: true);
        string rootKey = isDirectory ? "D:" : "F:";
        var streams = new List<FileOperationTransferUndoStreamSetSnapshot>();
        if (!isDirectory)
        {
            TransferFileStreamsSnapshot snapshot = CaptureFileStreamSnapshots(
                fullPath,
                isDirectory: false,
                cancellationToken: cancellationToken)["F:"];
            streams.Add(new FileOperationTransferUndoStreamSetSnapshot(
                rootKey,
                snapshot.EnumerationSupported,
                snapshot.AlternateStreams
                    .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(pair => new FileOperationTransferUndoStreamSnapshot(pair.Key, pair.Value))
                    .ToArray()));
        }
        return new FileOperationTransferUndoEvidence(
            [ToUndoObjectSnapshot(rootKey, root, isDirectory, 0, string.Empty)],
            streams);
    }

    internal static TransferFileSnapshot CaptureTransferDirectoryIdentity(string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath) || ReparsePointHelper.IsReparsePoint(fullPath))
        {
            throw new IOException($"通常directory identityを取得できません: {fullPath}");
        }
        TransferFileSnapshot snapshot = CaptureFileSnapshot(fullPath, isDirectory: true, requireIdentity: true);
        if ((snapshot.Attributes & FileAttributes.Directory) == 0
            || (snapshot.Attributes & FileAttributes.ReparsePoint) != 0
            || (snapshot.VolumeSerialNumber == 0 && snapshot.FileIndex == 0))
        {
            throw new IOException($"directory identityが不完全です: {fullPath}");
        }
        return snapshot;
    }

    internal static FileOperationDirectoryIdentity CaptureTransferDirectoryObjectIdentity(string path)
    {
        TransferFileSnapshot snapshot = CaptureTransferDirectoryIdentity(path);
        return new FileOperationDirectoryIdentity(
            snapshot.VolumeSerialNumber,
            snapshot.FileIndex,
            snapshot.CreationUtcTicks,
            snapshot.Attributes);
    }

    internal static bool TransferDirectoryObjectIdentityMatches(string path, FileOperationDirectoryIdentity expected)
    {
        try
        {
            FileOperationDirectoryIdentity actual = CaptureTransferDirectoryObjectIdentity(path);
            return actual == expected;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    internal static bool TransferUndoRootIdentityMatches(
        string path,
        bool isDirectory,
        FileOperationTransferUndoEvidence expected,
        out string? error)
    {
        try
        {
            string rootRelativePath = expected.Objects.FirstOrDefault(item => item.RelativePath is "D:" or "F:" or "L:")?.RelativePath
                ?? throw new IOException("undo evidenceにroot objectがありません。");
            if (!ReparsePointHelper.Exists(path))
            {
                error = "objectがありません。";
                return false;
            }
            FileOperationTransferUndoObjectSnapshot? root = expected.Objects.FirstOrDefault(item =>
                string.Equals(item.RelativePath, rootRelativePath, StringComparison.OrdinalIgnoreCase));
            if (root is null || root.IsDirectory != isDirectory)
            {
                error = "undo evidenceのroot typeが一致しません。";
                return false;
            }
            using SafeFileHandle handle = OpenPathHandle(
                path,
                FileReadAttributes,
                FileShareRead | FileShareWrite | FileShareDelete,
                isDirectory,
                openReparsePoint: true);
            FileOperationTransferUndoObjectSnapshot actual = SnapshotUndoObjectFromHandle(handle, path, root.RelativePath, isDirectory);
            bool matches = actual.VolumeSerialNumber == root.VolumeSerialNumber
                && actual.FileIndex == root.FileIndex
                && actual.CreationUtcTicks == root.CreationUtcTicks
                && actual.Attributes == root.Attributes
                && actual.IsDirectory == root.IsDirectory
                && actual.IsReparsePoint == root.IsReparsePoint
                && actual.ReparseTag == root.ReparseTag
                && string.Equals(actual.LinkTarget, root.LinkTarget, StringComparison.Ordinal);
            error = matches ? null : "root identityが記録時から変化しています。";
            return matches;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Deletes only the fixed evidence object set. Files and links are removed by an identity-checked
    /// handle; directories are removed bottom-up only after their immediate entry set is empty.
    /// Unknown entries, unsupported identity, or unsupported filesystems leave the retention intact.
    /// </summary>
    internal static bool TryDeleteTransferUndoEvidence(
        string rootPath,
        bool isDirectory,
        FileOperationTransferUndoEvidence expected,
        out string? error)
        => TryDeleteTransferUndoEvidence(rootPath, isDirectory, expected, CancellationToken.None, out _, out _, out _, out error);

    internal static bool TryDeleteTransferUndoEvidence(
        string rootPath,
        bool isDirectory,
        FileOperationTransferUndoEvidence expected,
        CancellationToken cancellationToken,
        out IReadOnlyList<string> deletedRelativePaths,
        out FileOperationTransferUndoEvidence? remainingEvidence,
        out string? error)
        => TryDeleteTransferUndoEvidence(
            rootPath,
            isDirectory,
            expected,
            cancellationToken,
            out deletedRelativePaths,
            out remainingEvidence,
            out _,
            out error);

    internal static bool TryDeleteTransferUndoEvidence(
        string rootPath,
        bool isDirectory,
        FileOperationTransferUndoEvidence expected,
        CancellationToken cancellationToken,
        out IReadOnlyList<string> deletedRelativePaths,
        out FileOperationTransferUndoEvidence? remainingEvidence,
        out bool mutationAttempted,
        out string? error)
    {
        var deleted = new List<string>();
        deletedRelativePaths = deleted;
        remainingEvidence = expected;
        mutationAttempted = false;
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                error = "このfilesystemではWindows handle identity削除を利用できないため対象を保持しました。";
                return false;
            }
            string fullRoot = Path.GetFullPath(rootPath);
            cancellationToken.ThrowIfCancellationRequested();
            FileOperationTransferUndoEvidence actual = CaptureTransferUndoEvidence(fullRoot, isDirectory, cancellationToken);
            if (!TransferUndoEvidenceIdentityAndContentEquals(expected, actual))
            {
                error = "削除前Evidenceが一致しません。対象を保持しました。";
                return false;
            }

            foreach (FileOperationTransferUndoObjectSnapshot snapshot in expected.Objects
                .Where(item => !item.IsDirectory || item.IsReparsePoint)
                .OrderByDescending(item => item.RelativePath.Length))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string path = ResolveUndoEvidenceObjectPath(fullRoot, snapshot.RelativePath);
                mutationAttempted = true;
                if (!TryDeleteEvidenceObject(path, snapshot, expected.StreamSets, out error))
                {
                    remainingEvidence = CaptureRemainingTransferUndoEvidence(fullRoot, expected, deleted, isDirectory);
                    return false;
                }
                deleted.Add(snapshot.RelativePath);
            }

            foreach (FileOperationTransferUndoObjectSnapshot snapshot in expected.Objects
                .Where(item => item.IsDirectory && !item.IsReparsePoint)
                .OrderByDescending(item => item.RelativePath.Length))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string path = ResolveUndoEvidenceObjectPath(fullRoot, snapshot.RelativePath);
                if (!ReparsePointHelper.Exists(path))
                {
                    error = $"記録済みdirectoryが削除前に見つかりません: {path}";
                    remainingEvidence = CaptureRemainingTransferUndoEvidence(fullRoot, expected, deleted, isDirectory);
                    return false;
                }
                if (Directory.EnumerateFileSystemEntries(path).Any())
                {
                    error = $"directoryに未知または未削除のentryがあるため保持しました: {path}";
                    remainingEvidence = CaptureRemainingTransferUndoEvidence(fullRoot, expected, deleted, isDirectory);
                    return false;
                }
                mutationAttempted = true;
                if (!TryDeleteEvidenceObject(path, snapshot, expected.StreamSets, out error))
                {
                    remainingEvidence = CaptureRemainingTransferUndoEvidence(fullRoot, expected, deleted, isDirectory);
                    return false;
                }
                deleted.Add(snapshot.RelativePath);
            }

            if (ReparsePointHelper.Exists(fullRoot))
            {
                error = $"固定Evidence object削除後にもrootが残っています: {fullRoot}";
                remainingEvidence = CaptureRemainingTransferUndoEvidence(fullRoot, expected, deleted, isDirectory);
                return false;
            }
            remainingEvidence = null;
            error = null;
            return true;
        }
        catch (OperationCanceledException)
        {
            string fullRoot = Path.GetFullPath(rootPath);
            if (deleted.Count == expected.Objects.Count && !ReparsePointHelper.Exists(fullRoot))
            {
                remainingEvidence = null;
                error = null;
                return true;
            }
            remainingEvidence = CaptureRemainingTransferUndoEvidence(fullRoot, expected, deleted, isDirectory);
            error = "Undoを中断しました。成立済みの削除を履歴へ反映しました。";
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception)
        {
            remainingEvidence = CaptureRemainingTransferUndoEvidence(Path.GetFullPath(rootPath), expected, deleted, isDirectory);
            error = ex.Message;
            return false;
        }
    }

    private static FileOperationTransferUndoEvidence? CaptureRemainingTransferUndoEvidence(
        string rootPath,
        FileOperationTransferUndoEvidence expected,
        IReadOnlyCollection<string> deletedRelativePaths,
        bool isDirectory)
    {
        HashSet<string> deleted = deletedRelativePaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        FileOperationTransferUndoObjectSnapshot[] remainingExpected = expected.Objects
            .Where(item => !deleted.Contains(item.RelativePath))
            .ToArray();
        if (remainingExpected.Length == 0)
        {
            return null;
        }
        if (!ReparsePointHelper.Exists(rootPath))
        {
            return null;
        }

        try
        {
            FileOperationTransferUndoEvidence actual = CaptureTransferUndoEvidence(rootPath, isDirectory, CancellationToken.None);
            var actualByPath = actual.Objects.ToDictionary(item => item.RelativePath, StringComparer.OrdinalIgnoreCase);
            foreach (FileOperationTransferUndoObjectSnapshot expectedObject in remainingExpected)
            {
                if (!actualByPath.TryGetValue(expectedObject.RelativePath, out FileOperationTransferUndoObjectSnapshot? actualObject))
                {
                    return null;
                }
                bool directoryMetadataMayChange = expectedObject.IsDirectory && !expectedObject.IsReparsePoint;
                if (!string.Equals(expectedObject.RelativePath, actualObject.RelativePath, StringComparison.OrdinalIgnoreCase)
                    || expectedObject.IsDirectory != actualObject.IsDirectory
                    || expectedObject.IsReparsePoint != actualObject.IsReparsePoint
                    || expectedObject.Length != actualObject.Length
                    || (!directoryMetadataMayChange && expectedObject.LastWriteUtcTicks != actualObject.LastWriteUtcTicks)
                    || expectedObject.Attributes != actualObject.Attributes
                    || expectedObject.VolumeSerialNumber != actualObject.VolumeSerialNumber
                    || expectedObject.FileIndex != actualObject.FileIndex
                    || expectedObject.CreationUtcTicks != actualObject.CreationUtcTicks
                    || expectedObject.ReparseTag != actualObject.ReparseTag
                    || !string.Equals(expectedObject.LinkTarget, actualObject.LinkTarget, StringComparison.Ordinal))
                {
                    return null;
                }
            }
            if (actual.Objects.Count != remainingExpected.Length)
            {
                return null;
            }

            HashSet<string> remainingPaths = remainingExpected.Select(item => item.RelativePath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            FileOperationTransferUndoStreamSetSnapshot[] expectedStreams = expected.StreamSets
                .Where(item => remainingPaths.Contains(item.RelativePath))
                .ToArray();
            foreach (FileOperationTransferUndoStreamSetSnapshot expectedSet in expectedStreams)
            {
                FileOperationTransferUndoStreamSetSnapshot? actualSet = actual.StreamSets.FirstOrDefault(item =>
                    string.Equals(item.RelativePath, expectedSet.RelativePath, StringComparison.OrdinalIgnoreCase));
                if (actualSet is null
                    || expectedSet.EnumerationSupported != actualSet.EnumerationSupported
                    || !expectedSet.Streams.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                        .SequenceEqual(actualSet.Streams.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)))
                {
                    return null;
                }
            }

            return new FileOperationTransferUndoEvidence(
                remainingExpected.Select(item => actualByPath[item.RelativePath]).ToArray(),
                expectedStreams.Select(expectedSet => actual.StreamSets.First(item =>
                    string.Equals(item.RelativePath, expectedSet.RelativePath, StringComparison.OrdinalIgnoreCase))).ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception)
        {
            return null;
        }
    }
    private static bool TryDeleteEvidenceObject(
        string path,
        FileOperationTransferUndoObjectSnapshot expected,
        IReadOnlyList<FileOperationTransferUndoStreamSetSnapshot> expectedStreams,
        out string? error)
    {
        try
        {
            if (!ReparsePointHelper.Exists(path))
            {
                error = $"記録済みobjectが削除前に見つかりません: {path}";
                return false;
            }
            using (SafeFileHandle handle = OpenPathHandle(
                path,
                DeleteAccess | FileReadAttributes,
                FileShareRead,
                expected.IsDirectory,
                openReparsePoint: true))
            {
                FileOperationTransferUndoObjectSnapshot actual = SnapshotUndoObjectFromHandle(
                    handle,
                    path,
                    expected.RelativePath,
                    expected.IsDirectory);
                bool snapshotMatches = string.Equals(actual.RelativePath, expected.RelativePath, StringComparison.OrdinalIgnoreCase)
                    && actual.IsDirectory == expected.IsDirectory
                    && actual.IsReparsePoint == expected.IsReparsePoint
                    && actual.Length == expected.Length
                    && (expected.IsDirectory && !expected.IsReparsePoint
                        || actual.LastWriteUtcTicks == expected.LastWriteUtcTicks)
                    && actual.Attributes == expected.Attributes
                    && actual.VolumeSerialNumber == expected.VolumeSerialNumber
                    && actual.FileIndex == expected.FileIndex
                    && actual.ReparseTag == expected.ReparseTag
                    && string.Equals(actual.LinkTarget, expected.LinkTarget, StringComparison.Ordinal);
                if (!snapshotMatches)
                {
                    error = $"object identity／属性が変化したため削除を保留しました: {path}";
                    return false;
                }
                if (!expected.IsDirectory && !expected.IsReparsePoint)
                {
                    FileOperationTransferUndoStreamSetSnapshot? expectedSet = expectedStreams.FirstOrDefault(set =>
                        string.Equals(set.RelativePath, expected.RelativePath, StringComparison.OrdinalIgnoreCase));
                    if (expectedSet is null)
                    {
                        error = $"file stream Evidenceがありません: {path}";
                        return false;
                    }
                    TransferFileStreamsSnapshot actualSet = CaptureAlternateStreams(path, CancellationToken.None);
                    var actualStreams = actualSet.AlternateStreams
                        .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(pair => new FileOperationTransferUndoStreamSnapshot(pair.Key, pair.Value))
                        .ToArray();
                    if (actualSet.EnumerationSupported != expectedSet.EnumerationSupported
                        || !actualStreams.SequenceEqual(expectedSet.Streams.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)))
                    {
                        error = $"file streamが変化したため削除を保留しました: {path}";
                        return false;
                    }
                }
                if (expected.IsDirectory && !expected.IsReparsePoint && Directory.EnumerateFileSystemEntries(path).Any())
                {
                    error = $"directoryに新しいentryがあるため削除を保留しました: {path}";
                    return false;
                }
                MarkHandleForDeletion(handle, path);
            }
            error = null;
            return !ReparsePointHelper.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static FileOperationTransferUndoObjectSnapshot SnapshotUndoObjectFromHandle(
        SafeFileHandle handle,
        string path,
        string relativePath,
        bool isDirectory)
    {
        TransferFileSnapshot snapshot = GetHandleSnapshot(handle, isDirectory);
        uint reparseTag = 0;
        string linkTarget = string.Empty;
        bool isReparsePoint = (snapshot.Attributes & FileAttributes.ReparsePoint) != 0;
        if (isReparsePoint)
        {
            if (!GetFileInformationByHandleEx(handle, FileAttributeTagInfoClass, out FileAttributeTagInfo tagInfo, (uint)Marshal.SizeOf<FileAttributeTagInfo>())
                || tagInfo.ReparseTag == 0)
            {
                throw new IOException($"reparse object identityを取得できません: {path}");
            }
            reparseTag = tagInfo.ReparseTag;
            FileSystemInfo info = isDirectory ? new DirectoryInfo(path) : new FileInfo(path);
            linkTarget = info.LinkTarget ?? throw new IOException($"link targetを読めません: {path}");
        }
        return new FileOperationTransferUndoObjectSnapshot(
            relativePath,
            isDirectory,
            isReparsePoint,
            snapshot.Length,
            snapshot.CreationUtcTicks,
            snapshot.LastWriteUtcTicks,
            snapshot.Attributes,
            snapshot.VolumeSerialNumber,
            snapshot.FileIndex,
            reparseTag,
            linkTarget);
    }

    private static string ResolveUndoEvidenceObjectPath(string root, string relativePath)
    {
        if (relativePath.Length < 2 || relativePath[1] != ':')
        {
            throw new IOException($"Undo Evidence path typeが不正です: {relativePath}");
        }
        string relative = relativePath[2..];
        if (relative.Length == 0) return root;
        string normalized = relative.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized)
            || normalized == ".."
            || normalized.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new IOException($"Undo Evidence pathがroot外です: {relativePath}");
        }
        string full = Path.GetFullPath(Path.Combine(root, normalized));
        string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException($"Undo Evidence pathがroot外です: {relativePath}");
        }
        return full;
    }

    internal static bool TransferUndoEvidenceEquals(
        FileOperationTransferUndoEvidence expected,
        FileOperationTransferUndoEvidence actual)
    {
        if (expected.Objects.Count != actual.Objects.Count
            || expected.StreamSets.Count != actual.StreamSets.Count)
        {
            return false;
        }

        for (int index = 0; index < expected.Objects.Count; index++)
        {
            if (expected.Objects[index] != actual.Objects[index])
            {
                return false;
            }
        }

        for (int index = 0; index < expected.StreamSets.Count; index++)
        {
            FileOperationTransferUndoStreamSetSnapshot left = expected.StreamSets[index];
            FileOperationTransferUndoStreamSetSnapshot right = actual.StreamSets[index];
            if (!string.Equals(left.RelativePath, right.RelativePath, StringComparison.OrdinalIgnoreCase)
                || left.EnumerationSupported != right.EnumerationSupported
                || left.Streams.Count != right.Streams.Count)
            {
                return false;
            }
            for (int streamIndex = 0; streamIndex < left.Streams.Count; streamIndex++)
            {
                if (!string.Equals(left.Streams[streamIndex].Name, right.Streams[streamIndex].Name, StringComparison.OrdinalIgnoreCase)
                    || left.Streams[streamIndex].Length != right.Streams[streamIndex].Length)
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static bool TransferUndoEvidenceIdentityAndContentEquals(
        FileOperationTransferUndoEvidence expected,
        FileOperationTransferUndoEvidence actual)
    {
        if (expected.Objects.Count != actual.Objects.Count
            || expected.StreamSets.Count != actual.StreamSets.Count)
        {
            return false;
        }

        for (int index = 0; index < expected.Objects.Count; index++)
        {
            FileOperationTransferUndoObjectSnapshot left = expected.Objects[index];
            FileOperationTransferUndoObjectSnapshot right = actual.Objects[index];
            bool directoryMetadataMayChange = left.IsDirectory && !left.IsReparsePoint;
            if (!string.Equals(left.RelativePath, right.RelativePath, StringComparison.OrdinalIgnoreCase)
                || left.IsDirectory != right.IsDirectory
                || left.IsReparsePoint != right.IsReparsePoint
                || left.Length != right.Length
                || (!directoryMetadataMayChange && left.LastWriteUtcTicks != right.LastWriteUtcTicks)
                || left.Attributes != right.Attributes
                || left.VolumeSerialNumber != right.VolumeSerialNumber
                || left.FileIndex != right.FileIndex
                || left.ReparseTag != right.ReparseTag
                || !string.Equals(left.LinkTarget, right.LinkTarget, StringComparison.Ordinal))
            {
                return false;
            }
        }

        for (int index = 0; index < expected.StreamSets.Count; index++)
        {
            FileOperationTransferUndoStreamSetSnapshot left = expected.StreamSets[index];
            FileOperationTransferUndoStreamSetSnapshot right = actual.StreamSets[index];
            if (!string.Equals(left.RelativePath, right.RelativePath, StringComparison.OrdinalIgnoreCase)
                || left.EnumerationSupported != right.EnumerationSupported
                || !left.Streams.OrderBy(stream => stream.Name, StringComparer.OrdinalIgnoreCase)
                    .SequenceEqual(right.Streams.OrderBy(stream => stream.Name, StringComparer.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        return true;
    }



    private static FileOperationTransferUndoObjectSnapshot ToUndoObjectSnapshot(
        string relativePath,
        TransferFileSnapshot snapshot,
        bool isDirectory,
        uint reparseTag,
        string linkTarget)
    {
        return new FileOperationTransferUndoObjectSnapshot(
            relativePath,
            isDirectory,
            (snapshot.Attributes & FileAttributes.ReparsePoint) != 0,
            snapshot.Length,
            snapshot.CreationUtcTicks,
            snapshot.LastWriteUtcTicks,
            snapshot.Attributes,
            snapshot.VolumeSerialNumber,
            snapshot.FileIndex,
            reparseTag,
            linkTarget);
    }

    private static FileOperationTransferUndoEvidence CreateFileUndoEvidence(
        TransferFileSnapshot identity,
        TransferFileStreamsSnapshot streams)
        => new(
            [ToUndoObjectSnapshot("F:", identity, isDirectory: false, reparseTag: 0, linkTarget: string.Empty)],
            [new FileOperationTransferUndoStreamSetSnapshot(
                "F:",
                streams.EnumerationSupported,
                streams.AlternateStreams
                    .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(pair => new FileOperationTransferUndoStreamSnapshot(pair.Key, pair.Value))
                    .ToArray())]);

    private static HashSet<string> CollectTransferUndoReparsePoints(
        string rootPath,
        bool isDirectory,
        CancellationToken cancellationToken)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!isDirectory)
        {
            return result;
        }

        var pending = new Stack<string>();
        pending.Push(rootPath);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = pending.Pop();
            foreach (string directory in Directory.EnumerateDirectories(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReparsePointHelper.IsReparsePoint(directory))
                {
                    result.Add(Path.GetFullPath(directory));
                }
                else
                {
                    pending.Push(directory);
                }
            }
            foreach (string file in Directory.EnumerateFiles(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReparsePointHelper.IsReparsePoint(file))
                {
                    result.Add(Path.GetFullPath(file));
                }
            }
        }

        return result;
    }

    internal static IReadOnlyDictionary<string, TransferFileStreamsSnapshot> CaptureFileStreamSnapshots(
        string rootPath,
        bool isDirectory,
        ISet<string>? excludedReparsePaths = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new SortedDictionary<string, TransferFileStreamsSnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, string path) in EnumerateRegularFiles(rootPath, isDirectory, excludedReparsePaths, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(key, CaptureAlternateStreams(path, cancellationToken));
        }
        return result;
    }

    private static IEnumerable<(string Key, string Path)> EnumerateRegularFiles(
        string rootPath,
        bool isDirectory,
        ISet<string>? excludedReparsePaths = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!isDirectory)
        {
            if (!File.Exists(rootPath) || ReparsePointHelper.IsReparsePoint(rootPath))
            {
                throw new IOException($"検査対象ファイルがありません、またはリンクです: {rootPath}");
            }
            yield return ("F:", Path.GetFullPath(rootPath));
            yield break;
        }

        string fullRoot = Path.GetFullPath(rootPath);
        var stack = new Stack<string>();
        stack.Push(fullRoot);
        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = stack.Pop();
            foreach (string directory in Directory.EnumerateDirectories(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReparsePointHelper.IsReparsePoint(directory))
                {
                    if (excludedReparsePaths?.Contains(Path.GetFullPath(directory)) == true)
                    {
                        continue;
                    }
                    throw new IOException($"検査中にリンクが検出されました: {directory}");
                }
                stack.Push(directory);
            }
            foreach (string file in Directory.EnumerateFiles(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReparsePointHelper.IsReparsePoint(file))
                {
                    if (excludedReparsePaths?.Contains(Path.GetFullPath(file)) == true)
                    {
                        continue;
                    }
                    throw new IOException($"検査中にリンクが検出されました: {file}");
                }
                string relative = Path.GetRelativePath(fullRoot, file).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                yield return ($"F:{relative}", file);
            }
        }
    }


    private static bool StreamSnapshotsMatch(
        TransferFileStreamsSnapshot? expected,
        TransferFileStreamsSnapshot actual)
        => expected is not null
            && expected.EnumerationSupported == actual.EnumerationSupported
            && expected.AlternateStreams.Count == actual.AlternateStreams.Count
            && expected.AlternateStreams.All(pair => actual.AlternateStreams.TryGetValue(pair.Key, out long size) && size == pair.Value);

    internal static TransferPreparedLinkSnapshot CapturePreparedLinkSnapshot(string path)
    {
        if (!OperatingSystem.IsWindows() || !ReparsePointHelper.Exists(path))
        {
            throw new IOException($"準備済みリンクをWindowsのobject identityで確認できません: {path}");
        }

        FileAttributes attributes = File.GetAttributes(path);
        bool isDirectory = (attributes & FileAttributes.Directory) != 0;
        using SafeFileHandle handle = OpenPathHandle(
            path,
            FileReadAttributes,
            FileShareRead,
            isDirectory,
            openReparsePoint: true);
        TransferFileSnapshot fileSnapshot = GetHandleSnapshot(handle, isDirectory);
        if ((fileSnapshot.Attributes & FileAttributes.ReparsePoint) == 0
            || !GetFileInformationByHandleEx(handle, FileAttributeTagInfoClass, out FileAttributeTagInfo tagInfo, (uint)Marshal.SizeOf<FileAttributeTagInfo>())
            || tagInfo.ReparseTag == 0)
        {
            throw new IOException($"準備済みリンクのreparse identityを取得できません: {path}");
        }

        FileSystemInfo info = isDirectory ? new DirectoryInfo(path) : new FileInfo(path);
        string? linkTarget = info.LinkTarget;
        if (string.IsNullOrWhiteSpace(linkTarget))
        {
            throw new IOException($"準備済みリンクの格納先を読み取れません: {path}");
        }
        return new TransferPreparedLinkSnapshot(fileSnapshot, tagInfo.ReparseTag, isDirectory, linkTarget);
    }

    internal static bool CheckpointIdentityMatchesCurrentState(
        TransferActionItemCheckpoint item,
        out string? failure)
    {
        failure = null;
        if (item.State == TransferItemExecutionState.Uncertain)
        {
            failure = "物理成立状態が未確定です。再実行しません。";
            return false;
        }

        try
        {
            if (item.State != TransferItemExecutionState.Completed && item.SourceIdentity is { } expectedSource)
            {
                if (!ReparsePointHelper.Exists(item.SourcePath))
                {
                    failure = $"checkpoint sourceがありません: {item.SourcePath}";
                    return false;
                }
                TransferFileSnapshot currentSource = item.IsReparsePoint
                    ? CapturePreparedLinkSnapshot(item.SourcePath).FileSnapshot
                    : CaptureFileSnapshot(
                        item.SourcePath,
                        item.IsDirectory,
                        requireIdentity: item.State == TransferItemExecutionState.DestinationCommitted);
                if (!SnapshotMatchesExpected(currentSource, expectedSource, item.IsDirectory))
                {
                    failure = $"checkpoint source identityが変化しました: {item.SourcePath}";
                    return false;
                }
            }
            else if (item.State == TransferItemExecutionState.DestinationCommitted && item.SourceIdentity is null)
            {
                failure = $"移動確定に必要なsource identityがありません: {item.SourcePath}";
                return false;
            }

            if (item.DestinationIdentity is not null
                || item.State is TransferItemExecutionState.Completed or TransferItemExecutionState.DestinationCommitted
                || item.CreatedDestinationDirectory)
            {
                if (item.DestinationIdentity is not { } expectedDestination || !ReparsePointHelper.Exists(item.DestinationPath))
                {
                    failure = $"checkpoint destination identityがありません: {item.DestinationPath}";
                    return false;
                }
                TransferFileSnapshot currentDestination = item.IsReparsePoint
                    ? CapturePreparedLinkSnapshot(item.DestinationPath).FileSnapshot
                    : CaptureFileSnapshot(item.DestinationPath, item.IsDirectory, requireIdentity: true);
                if (!SnapshotMatchesExpected(currentDestination, expectedDestination, item.IsDirectory))
                {
                    failure = $"checkpoint destination identityが変化しました: {item.DestinationPath}";
                    return false;
                }
            }

            if (item.IsReparsePoint && item.State is TransferItemExecutionState.Completed or TransferItemExecutionState.DestinationCommitted)
            {
                TransferPreparedLinkSnapshot destination = CapturePreparedLinkSnapshot(item.DestinationPath);
                if (item.DestinationLinkReparseTag is { } expectedTag && destination.ReparseTag != expectedTag
                    || item.DestinationLinkTarget is { } expectedTarget
                        && !string.Equals(destination.LinkTarget, expectedTarget, StringComparison.Ordinal))
                {
                    failure = $"checkpoint destination link kind／targetが変化しました: {item.DestinationPath}";
                    return false;
                }
                if (item.State == TransferItemExecutionState.DestinationCommitted)
                {
                    TransferPreparedLinkSnapshot source = CapturePreparedLinkSnapshot(item.SourcePath);
                    if (item.SourceLinkReparseTag is { } sourceTag && source.ReparseTag != sourceTag
                        || item.SourceLinkTarget is { } sourceTarget
                            && !string.Equals(source.LinkTarget, sourceTarget, StringComparison.Ordinal))
                    {
                        failure = $"checkpoint source link kind／targetが変化しました: {item.SourcePath}";
                        return false;
                    }
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            failure = ex.Message;
            return false;
        }
    }






    internal static TransferFileSnapshot CaptureFileSnapshot(string path, bool isDirectory, bool requireIdentity = false)
    {
        if (TryCaptureWindowsSnapshot(path, isDirectory, openReparsePoint: false, out TransferFileSnapshot windowsSnapshot))
        {
            return windowsSnapshot;
        }
        if (requireIdentity)
        {
            throw new IOException($"移動確定に必要なファイルidentityを取得できません。元データを保持します: {path}");
        }

        FileInfo? file = isDirectory ? null : new FileInfo(path);
        DirectoryInfo? directory = isDirectory ? new DirectoryInfo(path) : null;
        file?.Refresh();
        directory?.Refresh();
        return new TransferFileSnapshot(
            isDirectory ? 0 : file!.Length,
            (isDirectory ? directory!.CreationTimeUtc : file!.CreationTimeUtc).Ticks,
            (isDirectory ? directory!.LastWriteTimeUtc : file!.LastWriteTimeUtc).Ticks,
            isDirectory ? directory!.Attributes : file!.Attributes);
    }

    private static bool TryCaptureWindowsSnapshot(
        string path,
        bool isDirectory,
        bool openReparsePoint,
        out TransferFileSnapshot snapshot)
    {
        snapshot = default;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }
        try
        {
            using SafeFileHandle handle = OpenPathHandle(
                path,
                desiredAccess: FileReadAttributes,
                shareMode: FileShareRead | FileShareWrite | FileShareDelete,
                isDirectory,
                openReparsePoint);
            if (!GetFileInformationByHandle(handle, out ByHandleFileInformation information))
            {
                return false;
            }
            snapshot = SnapshotFromInformation(information, isDirectory);
            return snapshot.VolumeSerialNumber != 0 || snapshot.FileIndex != 0;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static TransferFileStreamsSnapshot CaptureAlternateStreams(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return new TransferFileStreamsSnapshot(false, new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase));
        }

        IntPtr search = FindFirstStreamW(path, 0, out FindStreamData data, 0);
        if (search == new IntPtr(-1))
        {
            int error = Marshal.GetLastWin32Error();
            if (error == ErrorHandleEof)
            {
                return new TransferFileStreamsSnapshot(true, new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase));
            }
            if (error is ErrorInvalidFunction or ErrorNotSupported)
            {
                return new TransferFileStreamsSnapshot(false, new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase));
            }
            throw new IOException($"代替データストリームを列挙できません: {path}", new Win32Exception(error));
        }

        var streams = new SortedDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                string name = data.StreamName ?? string.Empty;
                if (!name.Equals("::$DATA", StringComparison.OrdinalIgnoreCase))
                {
                    string normalized = name.EndsWith(":$DATA", StringComparison.OrdinalIgnoreCase)
                        ? name[..^6]
                        : name;
                    streams[normalized] = data.StreamSize;
                }
            }
            while (FindNextStreamW(search, out data));

            int endError = Marshal.GetLastWin32Error();
            if (endError != ErrorHandleEof)
            {
                throw new IOException($"代替データストリームの列挙が途中で失敗しました: {path}", new Win32Exception(endError));
            }
            return new TransferFileStreamsSnapshot(true, streams);
        }
        finally
        {
            FindClose(search);
        }
    }

    private static bool FileSnapshotMatches(string path, TransferFileSnapshot expected)
    {
        try
        {
            return SnapshotMatchesExpected(
                CaptureFileSnapshot(path, isDirectory: Directory.Exists(path)),
                expected,
                isDirectory: Directory.Exists(path));
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool FileSnapshotsEqual(
        IReadOnlyDictionary<string, TransferFileSnapshot> expected,
        IReadOnlyDictionary<string, TransferFileSnapshot> actual)
        => expected.Count == actual.Count
            && expected.All(pair => actual.TryGetValue(pair.Key, out TransferFileSnapshot snapshot) && snapshot == pair.Value);

    private static bool SnapshotMatchesExpected(TransferFileSnapshot actual, TransferFileSnapshot expected, bool isDirectory)
        => VerifiedFileSystemOperations.SnapshotMatchesExpected(actual, expected, isDirectory);

    internal static bool StreamSnapshotsEqual(
        IReadOnlyDictionary<string, TransferFileStreamsSnapshot>? left,
        IReadOnlyDictionary<string, TransferFileStreamsSnapshot>? right)
        => left is not null
            && right is not null
            && left.Count == right.Count
            && left.All(pair => right.TryGetValue(pair.Key, out TransferFileStreamsSnapshot? value)
                && value.EnumerationSupported == pair.Value.EnumerationSupported
                && value.AlternateStreams.Count == pair.Value.AlternateStreams.Count
                && pair.Value.AlternateStreams.All(stream => value.AlternateStreams.TryGetValue(stream.Key, out long size) && size == stream.Value));







    private const uint DeleteAccess = 0x00010000;
    private const uint FileReadAttributes = 0x00000080;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint FileShareDelete = 0x00000004;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const int FileDispositionInfoClass = 4;
    private const int FileAttributeTagInfoClass = 9;
    private const int ErrorInvalidFunction = 1;
    private const int ErrorHandleEof = 38;
    private const int ErrorNotSupported = 50;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public NativeFileTime CreationTime;
        public NativeFileTime LastAccessTime;
        public NativeFileTime LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FindStreamData
    {
        public long StreamSize;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)]
        public string? StreamName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool DeleteFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInfo
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    private static SafeFileHandle OpenPathHandle(
        string path,
        uint desiredAccess,
        uint shareMode,
        bool isDirectory,
        bool openReparsePoint)
        => VerifiedFileSystemOperations.OpenPathHandle(path, desiredAccess, shareMode, isDirectory, openReparsePoint);

    internal static TransferFileSnapshot? TryCaptureFileIdentity(string path, bool isDirectory = false)
    {
        try
        {
            using SafeFileHandle handle = OpenPathHandle(
                ToExtendedWindowsPath(path),
                FileReadAttributes,
                0x00000007u, // FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE
                isDirectory: isDirectory,
                openReparsePoint: true);
            return GetHandleSnapshot(handle, isDirectory: isDirectory);
        }
        catch
        {
            return null;
        }
    }

    private static TransferFileSnapshot GetHandleSnapshot(SafeFileHandle handle, bool isDirectory)
        => VerifiedFileSystemOperations.GetHandleSnapshot(handle, isDirectory);

    private static TransferFileSnapshot SnapshotFromInformation(ByHandleFileInformation information, bool isDirectory)
    {
        static long ToUtcTicks(NativeFileTime value)
        {
            long fileTime = unchecked((long)(((ulong)value.HighDateTime << 32) | value.LowDateTime));
            return DateTime.FromFileTimeUtc(fileTime).Ticks;
        }

        long length = isDirectory ? 0 : unchecked((long)(((ulong)information.FileSizeHigh << 32) | information.FileSizeLow));
        ulong fileIndex = ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow;
        return new TransferFileSnapshot(
            length,
            ToUtcTicks(information.CreationTime),
            ToUtcTicks(information.LastWriteTime),
            (FileAttributes)information.FileAttributes,
            information.VolumeSerialNumber,
            fileIndex);
    }

    private static void MarkHandleForDeletion(SafeFileHandle handle, string path)
        => VerifiedFileSystemOperations.MarkHandleForDeletion(handle, path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetFileInformationByHandle")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetFileInformationByHandleEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle file,
        int fileInformationClass,
        out FileAttributeTagInfo fileInformation,
        uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetFileInformationByHandle")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle file,
        int fileInformationClass,
        ref FileDispositionInfo fileInformation,
        uint bufferSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "FindFirstStreamW")]
    private static extern IntPtr FindFirstStreamW(string fileName, int infoLevel, out FindStreamData streamData, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "FindNextStreamW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextStreamW(IntPtr findStream, out FindStreamData streamData);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "FindClose")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr findFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CopyFileExW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CopyFileExW(
        string existingFileName,
        string newFileName,
        CopyProgressRoutine progressRoutine,
        IntPtr data,
        [MarshalAs(UnmanagedType.Bool)] ref bool cancel,
        uint copyFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "MoveFileExW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileExW(string existingFileName, string newFileName, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumePathNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNameW(
        string fileName,
        StringBuilder volumePathName,
        uint bufferLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumeNameForVolumeMountPointW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(
        string volumeMountPoint,
        StringBuilder volumeName,
        uint bufferLength);
}

internal readonly record struct TransferDirectoryManifestWorkItem(
    int ActionIndex,
    string SourcePath,
    TransferPathSnapshot? SourceSnapshot);

/// <summary>
/// Copies the existing byte-manifest scan path into one cancellable background worker.
/// Results are published as soon as each directory is measured and can be reused by the
/// corresponding transfer action, so capacity discovery does not serialize all transfers.
/// </summary>
internal sealed class TransferDirectoryManifestPrefetcher : IDisposable
{
    private sealed record ManifestResult(string SourcePath, IReadOnlyDictionary<string, long>? Manifest);

    private sealed class Entry(TransferDirectoryManifestWorkItem workItem)
    {
        public TransferDirectoryManifestWorkItem WorkItem { get; } = workItem;
        public TaskCompletionSource<ManifestResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly object _gate = new();
    private readonly Dictionary<int, Entry> _entries;
    private readonly HashSet<int> _invalidatedActionIndexes = [];
    private readonly CancellationTokenSource _cancellation;
    private readonly CancellationToken _cancellationToken;
    private readonly Func<string, CancellationToken, IReadOnlyDictionary<string, long>> _captureManifest;
    private readonly Action<int, string, IReadOnlyDictionary<string, long>> _reportManifest;
    private readonly Task _worker;
    private bool _disposed;

    internal TransferDirectoryManifestPrefetcher(
        IReadOnlyList<TransferDirectoryManifestWorkItem> workItems,
        Func<string, CancellationToken, IReadOnlyDictionary<string, long>> captureManifest,
        Action<int, string, IReadOnlyDictionary<string, long>> reportManifest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workItems);
        _captureManifest = captureManifest ?? throw new ArgumentNullException(nameof(captureManifest));
        _reportManifest = reportManifest ?? throw new ArgumentNullException(nameof(reportManifest));
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _cancellationToken = _cancellation.Token;
        _entries = workItems.ToDictionary(item => item.ActionIndex, item => new Entry(item));
        _worker = workItems.Count == 0
            ? Task.CompletedTask
            : Task.Run(() => CaptureInOrder(workItems), CancellationToken.None);
    }

    internal async Task<IReadOnlyDictionary<string, long>?> GetManifestAsync(
        int actionIndex,
        string sourcePath,
        TransferPathSnapshot? sourceSnapshot,
        CancellationToken cancellationToken)
    {
        Entry? entry;
        lock (_gate)
        {
            _entries.TryGetValue(actionIndex, out entry);
        }
        if (entry is null)
        {
            return null;
        }

        if (!entry.Completion.Task.IsCompleted)
        {
            return null;
        }

        ManifestResult result;
        try
        {
            result = await entry.Completion.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception)
        {
            return null;
        }
        lock (_gate)
        {
            _entries.Remove(actionIndex);
            if (_disposed
                || _invalidatedActionIndexes.Contains(actionIndex)
                || !string.Equals(Path.GetFullPath(sourcePath), result.SourcePath, StringComparison.OrdinalIgnoreCase)
                || entry.WorkItem.SourceSnapshot != sourceSnapshot)
            {
                return null;
            }
            return result.Manifest;
        }
    }

    internal void Invalidate(int actionIndex)
    {
        lock (_gate)
        {
            _invalidatedActionIndexes.Add(actionIndex);
        }
    }

    private void CaptureInOrder(IReadOnlyList<TransferDirectoryManifestWorkItem> workItems)
    {
        try
        {
            foreach (TransferDirectoryManifestWorkItem item in workItems)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                string fullPath = Path.GetFullPath(item.SourcePath);
                lock (_gate)
                {
                    if (_disposed || _invalidatedActionIndexes.Contains(item.ActionIndex))
                    {
                        _entries[item.ActionIndex].Completion.TrySetResult(new ManifestResult(fullPath, null));
                        continue;
                    }
                }
                IReadOnlyDictionary<string, long>? manifest = null;
                try
                {
                    manifest = _captureManifest(fullPath, _cancellationToken);
                }
                catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception)
                {
                    // Capacity measurement is advisory; the normal transfer path retries
                    // its own manifest capture and remains responsible for transfer errors.
                }

                var result = new ManifestResult(fullPath, manifest);
                lock (_gate)
                {
                    if (!_disposed && !_invalidatedActionIndexes.Contains(item.ActionIndex))
                    {
                        if (manifest is not null)
                        {
                            try
                            {
                                _reportManifest(item.ActionIndex, fullPath, manifest);
                            }
                            catch (Exception)
                            {
                                // A presentation update must not fail transfer preparation.
                            }
                        }
                        _entries[item.ActionIndex].Completion.TrySetResult(result);
                    }
                    else
                    {
                        _entries[item.ActionIndex].Completion.TrySetResult(new ManifestResult(fullPath, null));
                    }
                }
            }
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            lock (_gate)
            {
                foreach (Entry entry in _entries.Values)
                {
                    entry.Completion.TrySetResult(new ManifestResult(Path.GetFullPath(entry.WorkItem.SourcePath), null));
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _cancellation.Cancel();
        }
        _ = _worker.ContinueWith(
            _ => _cancellation.Dispose(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
