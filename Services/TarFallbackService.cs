using System.Diagnostics;
using System.Text;
using MidFD.Models;

namespace MidFD.Services;

/// <summary>
/// Windows 標準の tar.exe (bsdtar) を使用したアーカイブ操作のフォールバックを提供します。
/// Windows 11 24H2 以降の環境を主な対象とし、7z/TAR の作成・展開、RAR の展開に対応します。
/// </summary>
public static class TarFallbackService
{
    private const string TarExe = "tar.exe";
    internal const int MaxCapturedChars = 16 * 1024 * 1024;
    internal const int MaxOutputLineChars = 256 * 1024;

    private sealed class OutputLimitExceededException : IOException { }

    private sealed class CallbackFailureObservedException : Exception { }

    /// <summary>
    /// tar.exe が実行可能か確認します。
    /// </summary>
    public static bool IsAvailable()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var result = RunTar(["--version"], timeout.Token);
        return result.ExitCode == 0 && result.Output.Contains("bsdtar", StringComparison.Ordinal);
    }

    /// <summary>
    /// アーカイブの内容一覧を取得します。
    /// </summary>
    public static (int ExitCode, string Output, string Error) List(
        string archivePath,
        CancellationToken token = default)
    {
        // -tf: 内容一覧
        var args = new List<string> { "-tf", archivePath };
        return RunTar(args, token).ToLegacyTuple();
    }

    /// <summary>
    /// アーカイブを解凍します。
    /// </summary>
    public static ArchiveCommandResult Unpack(
        string archivePath,
        string destinationDirectory,
        IEnumerable<string>? selectedEntries = null,
        CancellationToken token = default,
        Action<string>? onOutputLine = null)
        => UnpackWithExpectations(archivePath, destinationDirectory, selectedEntries, approvedExpectations: null, token, onOutputLine);

    internal static ArchiveCommandResult UnpackWithExpectations(
        string archivePath,
        string destinationDirectory,
        IEnumerable<string>? selectedEntries,
        IReadOnlyDictionary<string, DestinationExpectation>? approvedExpectations,
        CancellationToken token = default,
        Action<string>? onOutputLine = null,
        ArchiveExtractionProgressTracker? tracker = null,
        ArchiveExtractionPrePublishCancellationTestSeam? prePublishCancellationTestSeam = null)
    {
        string fullTargetDir;
        string stagingDir;
        VerifiedObjectStamp? stagingStamp = null;
        bool preserveStagingOnUncertain = false;
        try
        {
            fullTargetDir = Path.GetFullPath(destinationDirectory);
            if (File.Exists(fullTargetDir))
            {
                throw new IOException($"展開先パスと同名のファイルが存在するため展開できません: {fullTargetDir}");
            }
            string stagingParent = Path.GetDirectoryName(fullTargetDir) ?? fullTargetDir;
            Directory.CreateDirectory(stagingParent);
            stagingDir = Path.Combine(stagingParent, $".midfd-tar-tmp-{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingDir);
            stagingStamp = VerifiedFileSystemOperations.CaptureRequired(stagingDir);
        }
        catch (Exception ex)
        {
            return new ArchiveCommandResult(
                -1,
                string.Empty,
                string.Empty,
                ArchiveExecutionFailureKind.DestinationUnavailable,
                ex.Message);
        }

        try
        {
            // -xvf: 展開, 詳細出力 (展開時は -a (auto-detect) が一部の tar で警告・失敗の原因となるため -x を優先)
            // -C: 出力先指定 (同一親の一時stagingへ展開し、成功後に共通確定境界で確定移動する)
            var args = new List<string> { "-xvf", archivePath, "-C", stagingDir };
            if (selectedEntries != null)
            {
                args.AddRange(selectedEntries);
            }

            var res = RunTar(args, token, onOutputLine);
            if (res.ExitCode == 0 && !token.IsCancellationRequested)
            {
                prePublishCancellationTestSeam?.CancelAfterSuccessfulProcess(res);
            }
            if (token.IsCancellationRequested)
            {
                return new ArchiveCommandResult(
                    -1,
                    res.StandardOutput,
                    res.StandardError,
                    ArchiveExecutionFailureKind.Canceled);
            }
            if (res.ExitCode != 0)
            {
                return res;
            }

            try
            {
                Directory.CreateDirectory(fullTargetDir);
                ArchiveExtractService.PublishStagingEntries(stagingDir, fullTargetDir, approvedExpectations, token, tracker);
                return res;
            }
            catch (ExtractionCommitUncertainException)
            {
                preserveStagingOnUncertain = true;
                throw;
            }
            catch (OperationCanceledException)
            {
                return new ArchiveCommandResult(
                    -1,
                    res.StandardOutput,
                    res.StandardError,
                    ArchiveExecutionFailureKind.Canceled);
            }
            catch (Exception ex)
            {
                return new ArchiveCommandResult(
                    -1,
                    res.StandardOutput,
                    res.StandardError,
                    ArchiveExecutionFailureKind.ExecutionFailed,
                    ex.Message);
            }
        }
        finally
        {
            ArchiveExtractService.CleanupOwnedStagingDirectory(stagingDir, stagingStamp, preserveStagingOnUncertain);
        }
    }

    /// <summary>
    /// アーカイブを作成します。
    /// </summary>
    public static (int ExitCode, string Output, string Error) Pack(
        string outputPath,
        string baseDirectory,
        IEnumerable<string> relativePaths,
        CancellationToken token = default,
        Action<string>? onOutputLine = null)
    {
        // -acvf: 自動判別作成, 詳細出力
        // -C: 基準ディレクトリ指定
        var args = new List<string> { "-acvf", outputPath, "-C", baseDirectory };
        args.AddRange(relativePaths);

        return RunTar(args, token, onOutputLine).ToLegacyTuple();
    }

    private static ArchiveCommandResult RunTar(
        IEnumerable<string> args,
        CancellationToken token,
        Action<string>? onOutputLine = null)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // Observed Windows tar.exe (bsdtar 3.8.9) emits redirected names in the active ANSI code page.
        // A Japanese filename was CP932 on stdout and stderr even with ConsoleOutputCP=65001.
        Encoding nativeEncoding = Encoding.GetEncoding(0);
        var start = new ProcessStartInfo(TarExe)
        {
            StandardOutputEncoding = nativeEncoding,
            StandardErrorEncoding = nativeEncoding
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        return RunProcess(start, token, onOutputLine);
    }

    internal static ArchiveCommandResult RunProcess(
        ProcessStartInfo start, CancellationToken token, Action<string>? onOutputLine = null)
    {
        if (token.IsCancellationRequested)
        {
            return new ArchiveCommandResult(-1, string.Empty, string.Empty, ArchiveExecutionFailureKind.Canceled);
        }
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.StandardOutputEncoding ??= Encoding.UTF8;
        start.StandardErrorEncoding ??= Encoding.UTF8;
        var output = new StringBuilder();
        var error = new StringBuilder();
        var callbackLock = new object();
        var failureLock = new object();
        Exception? callbackError = null;
        ArchiveExecutionFailureKind failureKind = ArchiveExecutionFailureKind.None;
        bool cancellationRequestedWhileRunning = false;
        using var process = new Process { StartInfo = start };
        Task stdout = Task.CompletedTask, stderr = Task.CompletedTask;
        bool started = false;
        int code = -1;
        string failure = string.Empty;
        int captured = 0;
        void RecordFailureKind(ArchiveExecutionFailureKind kind)
        {
            lock (failureLock)
            {
                if (failureKind == ArchiveExecutionFailureKind.None)
                {
                    failureKind = kind;
                }
            }
        }
        void RecordCancellation()
        {
            lock (failureLock)
            {
                cancellationRequestedWhileRunning = true;
                failureKind = ArchiveExecutionFailureKind.Canceled;
            }
        }
        bool WasCancellationRequestedWhileRunning()
        {
            lock (failureLock)
            {
                return cancellationRequestedWhileRunning;
            }
        }
        ArchiveExecutionFailureKind GetFailureKind()
        {
            lock (failureLock)
            {
                return failureKind;
            }
        }
        void RecordCallbackError(Exception exception, ArchiveExecutionFailureKind kind)
        {
            lock (failureLock)
            {
                callbackError ??= exception;
                if (failureKind == ArchiveExecutionFailureKind.None)
                {
                    failureKind = kind;
                }
            }
        }
        void RecordProcessFailure(ArchiveExecutionFailureKind kind, string detail)
        {
            lock (failureLock)
            {
                if (failureKind == ArchiveExecutionFailureKind.None)
                {
                    failureKind = kind;
                }
                if (!string.IsNullOrWhiteSpace(detail))
                {
                    failure = string.IsNullOrWhiteSpace(failure)
                        ? detail
                        : failure + Environment.NewLine + detail;
                }
            }
        }
        void OutputLimit() => RecordCallbackError(
            new OutputLimitExceededException(),
            ArchiveExecutionFailureKind.OutputLimitExceeded);
        async Task Drain(StreamReader reader, StringBuilder buffer)
        {
            char[] chunk = new char[4096];
            var line = new StringBuilder();
            bool omitLine = false;
            void Publish()
            {
                if (line.Length > 0 && line[^1] == '\r') line.Length--;
                if (!omitLine && Volatile.Read(ref callbackError) == null)
                {
                    if (Interlocked.Add(ref captured, line.Length + Environment.NewLine.Length) > MaxCapturedChars) OutputLimit();
                    else
                    {
                        string text = line.ToString();
                        buffer.AppendLine(text);
                        lock (callbackLock)
                        {
                            if (Volatile.Read(ref callbackError) == null)
                            {
                                try { onOutputLine?.Invoke(text); }
                                catch (Exception ex)
                                {
                                    RecordCallbackError(ex, ArchiveExecutionFailureKind.OutputCallbackFailed);
                                }
                            }
                        }
                    }
                }
                line.Clear(); omitLine = false;
            }
            int count;
            while ((count = await reader.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    if (chunk[i] == '\n') { Publish(); continue; }
                    if (omitLine || Volatile.Read(ref callbackError) != null) continue;
                    if (line.Length >= MaxOutputLineChars) { OutputLimit(); line.Clear(); omitLine = true; }
                    else line.Append(chunk[i]);
                }
            }
            if (line.Length > 0) Publish();
        }

        using CancellationTokenRegistration cancellationRegistration = token.Register(() =>
        {
            bool hasExited;
            try { hasExited = process.HasExited; }
            catch (InvalidOperationException) { hasExited = false; }
            if (!hasExited)
            {
                RecordCancellation();
            }
        });

        if (token.IsCancellationRequested)
        {
            RecordCancellation();
        }

        try
        {
            if (token.IsCancellationRequested)
            {
                RecordCancellation();
                return new ArchiveCommandResult(-1, string.Empty, string.Empty, GetFailureKind());
            }

            started = process.Start();
            stdout = Task.Run(() => Drain(process.StandardOutput, output));
            stderr = Task.Run(() => Drain(process.StandardError, error));
            while (!process.WaitForExit(50))
            {
                token.ThrowIfCancellationRequested();
                if (Volatile.Read(ref callbackError) != null)
                    throw new CallbackFailureObservedException();
                if (stdout.IsFaulted) stdout.GetAwaiter().GetResult();
                if (stderr.IsFaulted) stderr.GetAwaiter().GetResult();
            }
            code = process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            RecordCancellation();
        }
        catch (CallbackFailureObservedException)
        {
            // The drain task has already stored the typed callback failure and its raw detail.
        }
        catch (Exception ex)
        {
            RecordProcessFailure(started
                ? ArchiveExecutionFailureKind.ExecutionFailed
                : ArchiveExecutionFailureKind.ProcessStartFailed,
                ex.Message);
        }
        finally
        {
            if (started)
            {
                try
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                    // Cancellation never returns while the child may still be writing files.
                    process.WaitForExit();
                }
                catch (Exception ex) { RecordProcessFailure(ArchiveExecutionFailureKind.ExecutionFailed, ex.Message); }
                try { Task.WhenAll(stdout, stderr).GetAwaiter().GetResult(); }
                catch (Exception ex) { RecordProcessFailure(ArchiveExecutionFailureKind.ExecutionFailed, ex.Message); }
            }
        }

        if (code != 0 && GetFailureKind() == ArchiveExecutionFailureKind.None)
        {
            RecordFailureKind(ArchiveExecutionFailureKind.ProcessFailed);
        }

        Exception? recordedCallbackError = Volatile.Read(ref callbackError);
        var diagnosticParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(failure))
        {
            diagnosticParts.Add(failure);
        }
        ArchiveExecutionFailureKind completedFailureKind = WasCancellationRequestedWhileRunning()
            ? ArchiveExecutionFailureKind.Canceled
            : GetFailureKind();
        if (recordedCallbackError is not null
            && recordedCallbackError is not OutputLimitExceededException
            && !string.IsNullOrWhiteSpace(recordedCallbackError.Message)
            && !diagnosticParts.Contains(recordedCallbackError.Message, StringComparer.Ordinal))
        {
            diagnosticParts.Add(recordedCallbackError.Message);
        }
        string? diagnosticMessage = diagnosticParts.Count == 0
            ? null
            : string.Join(Environment.NewLine, diagnosticParts);

        return new ArchiveCommandResult(
            completedFailureKind == ArchiveExecutionFailureKind.None || completedFailureKind == ArchiveExecutionFailureKind.ProcessFailed
                ? code
                : -1,
            output.ToString(),
            error.ToString(),
            completedFailureKind,
            diagnosticMessage);
    }
}
