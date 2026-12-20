using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MidFD.Configuration;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Runtime;

internal interface IViewerPreviewUiPort
{
    bool IsViewerMode { get; }
    int VisibleLineCount { get; }
    bool IsLatestRequest(int requestId, string path, CancellationToken token);
    TextPreviewEncodingOverride GetTextPreviewEncodingOverride();
    void ClearPreview(string message, int requestId);
    void ApplyViewerChromeState();
    void ApplyViewerStatus(string reason);
    void ShowStatusMessage(string message);
    void ReturnToBrowserForVideo();
    void ApplyImagePreview(string path);
    void ApplyVideoPreview(string path);
    void ApplyTextPreview(TextPreviewContent content);
    void ApplyMarkdownPreview(string text, string path, MarkdownViewerMode mode);
    void ApplyDelimitedPreview(DelimitedTextTable table);
    bool IsSearchHitPreviewPending(string path);
    void ApplyContentSearchPreviewCompletion(int requestId, string path, PreviewKind kind, string result);
    void ApplySqlitePreview(string text);
    void ApplyBinaryPreview(string text);
    void BeginLargeTextPreview(LargeFilePreviewState state);
    Task ApplyLargeTextInitialDisplayAsync(LargeFilePreviewState state, int requestId, CancellationToken token);
}

/// <summary>
/// Text Previewのrequest lifecycleと内容分岐を担当する。
/// WinForms controlやMainFormを参照せず、表示反映は型付きUI portへ返す。
/// </summary>
internal sealed class ViewerPreviewApplicationCoordinator
{
    private readonly ViewerSessionState _state;
    private readonly PreviewApplicationCoordinator _contentCoordinator;
    private readonly ViewerWorkflowApplicationCoordinator _workflow;
    private readonly SettingsApplicationCoordinator _settings;
    private readonly PreviewDiagnosticDelayService _diagnosticDelayService = new();

    public ViewerPreviewApplicationCoordinator(
        ViewerSessionState state,
        PreviewApplicationCoordinator contentCoordinator,
        ViewerWorkflowApplicationCoordinator workflow,
        SettingsApplicationCoordinator settings)
    {
        _state = state;
        _contentCoordinator = contentCoordinator;
        _workflow = workflow;
        _settings = settings;
    }

    public bool RequestRefresh(
        string? requestPath,
        bool force,
        PreviewKind? previewKindOverride,
        IViewerPreviewUiPort ui)
    {
        if (string.IsNullOrWhiteSpace(requestPath))
        {
            _state.PreviewRequests.Cancel();
            _state.LastRequestedPath = null;
            _state.CurrentPreviewTarget = null;
            _state.AutoPreviewSuppressed = false;
            _state.LastAutoPreviewSuppressedMessage = null;
            ClearPreview(ui, "選択なしのためプレビューなし", -1);
            return false;
        }

        PreviewKind shallowKind = _workflow.ResolveEffectivePreviewKind(requestPath);
        if (!force && !ViewerWorkflowApplicationCoordinator.IsBrowserAutoPreviewEligible(shallowKind))
        {
            string message = ViewerWorkflowApplicationCoordinator.GetBrowserAutoPreviewSuppressedMessage(shallowKind);
            if (!(_state.AutoPreviewSuppressed
                && string.Equals(_state.LastAutoPreviewSuppressedMessage, message, StringComparison.Ordinal)))
            {
                ClearPreview(ui, message, -1);
            }
            _state.CurrentPreviewTarget = requestPath;
            _state.AutoPreviewSuppressed = true;
            _state.LastAutoPreviewSuppressedMessage = message;
            return false;
        }

        if (!force
            && string.Equals(_state.LastRequestedPath, requestPath, StringComparison.OrdinalIgnoreCase)
            && _state.PreviewRequests.IsInFlight)
        {
            return false;
        }

        _state.AutoPreviewSuppressed = false;
        _state.LastAutoPreviewSuppressedMessage = null;
        if (_state.Mode == ViewerApplicationMode.Viewer) ClearDisplayedPreview();
        _state.PreviewRequests.Cancel();
        CancellationToken token = _state.PreviewRequests.StartNewRequest(out int requestId);
        _state.ExchangeActiveRequestId(requestId);
        _state.LastRequestedPath = requestPath;
        LogService.Info($"[PreviewRequest] queued reqId={requestId} requestPath={requestPath} force={force}");
        _ = RunAsync(requestId, requestPath, token, previewKindOverride, ui);
        return true;
    }

    public void CancelRequest()
    {
        _state.PreviewRequests.Cancel();
    }

    public async Task RunAsync(
        int requestId,
        string requestPath,
        CancellationToken token,
        PreviewKind? previewKindOverride,
        IViewerPreviewUiPort ui)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        string result = "Completed";
        string stage = "Start";
        PreviewKind resolvedKind = PreviewKind.None;
        Exception? failure = null;

        try
        {
            if (ui.IsViewerMode)
            {
                await Task.Yield();
            }
            else
            {
                await Task.Delay(150, token).ConfigureAwait(true);
            }

            await _diagnosticDelayService.DelayAsync(
                "Preview",
                requestPath,
                _diagnosticDelayService.PreviewDelayMs,
                token).ConfigureAwait(true);

            if (!ui.IsLatestRequest(requestId, requestPath, token))
            {
                result = "Superseded";
                stage = "Debounce";
                return;
            }

            _state.LargeFileState = null;
            if (Directory.Exists(requestPath))
            {
                result = "SkippedDirectory";
                stage = "DirectoryGuard";
                ClearPreview(ui, "プレビュー対象外", requestId);
                return;
            }

            if (!string.Equals(_state.CurrentPreviewTarget, requestPath, StringComparison.OrdinalIgnoreCase))
            {
                ClearPreview(ui, string.Empty, requestId);
                _state.CurrentPreviewTarget = requestPath;
            }

            await _diagnosticDelayService.DelayAsync(
                "PreviewKind",
                requestPath,
                _diagnosticDelayService.PreviewKindDelayMs,
                token).ConfigureAwait(true);

            (PreviewKind rawKind, TextPreviewProbeResult? probe) = await Task.Run(
                () =>
                {
                    if (previewKindOverride is { } selectedKind)
                    {
                        return (selectedKind, (TextPreviewProbeResult?)null);
                    }

                    PreviewKind detectedKind = PreviewService.GetPreviewKind(
                        requestPath,
                        out TextPreviewProbeResult? detectedProbe);
                    return (detectedKind, detectedProbe);
                },
                token).ConfigureAwait(true);

            PreviewKind kind = _workflow.ResolveEffectivePreviewKind(
                requestPath,
                rawKind);
            resolvedKind = kind;
            if (!ui.IsLatestRequest(requestId, requestPath, token))
            {
                result = "Superseded";
                stage = "AfterKind";
                return;
            }

            if (kind == PreviewKind.None)
            {
                result = "SkippedUnsupported";
                stage = "KindNone";
                ClearPreview(ui, $"プレビュー対象外\n{Path.GetExtension(requestPath)}", requestId);
                return;
            }

            ClearPreview(ui, "プレビュー読み込み中...", requestId);
            await ApplyKindAsync(kind, requestPath, probe, requestId, token, ui).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            result = "Canceled";
            stage = "Canceled";
        }
        catch (Exception ex)
        {
            result = "Failed";
            stage = "Exception";
            failure = ex;
            if (ui.IsLatestRequest(requestId, requestPath, token))
            {
                ClearPreview(ui, $"エラー: {ex.Message}", requestId);
            }
        }
        finally
        {
            string error = failure == null
                ? string.Empty
                : $" exceptionType='{failure.GetType().Name}' message='{failure.Message}'";
            LogService.Info(
                $"[PreviewRequest] completed reqId={requestId} result={result} stage='{stage}' " +
                $"kind={resolvedKind} elapsedMs={stopwatch.ElapsedMilliseconds} path='{requestPath}'{error}");
            ui.ApplyContentSearchPreviewCompletion(requestId, requestPath, resolvedKind, result);
            if (_state.ActiveRequestId == requestId)
            {
                _state.PreviewRequests.EndRequest(requestId);
            }
        }
    }

    private async Task ApplyKindAsync(
        PreviewKind kind,
        string path,
        TextPreviewProbeResult? probe,
        int requestId,
        CancellationToken token,
        IViewerPreviewUiPort ui)
    {
        switch (kind)
        {
            case PreviewKind.Image:
                await DelayOpenAsync(path, token).ConfigureAwait(true);
                if (!ui.IsLatestRequest(requestId, path, token)) return;
                _state.CurrentKind = PreviewKind.Image;
                ui.ApplyImagePreview(path);
                ClearDisplayedPreview();
                return;

            case PreviewKind.Video:
                await DelayOpenAsync(path, token).ConfigureAwait(true);
                if (ui.IsViewerMode)
                {
                    _state.Mode = ViewerApplicationMode.Browser;
                    _state.CurrentKind = PreviewKind.None;
                    ui.ReturnToBrowserForVideo();
                    ui.ShowStatusMessage("動画はMidPlayerで再生します。ZはWindowsの関連付けで開きます。");
                }
                _state.CurrentKind = PreviewKind.Video;
                ui.ApplyVideoPreview(path);
                ClearDisplayedPreview();
                return;

            case PreviewKind.Text:
                await DelayOpenAsync(path, token).ConfigureAwait(true);
                TextPreviewContent text = await _contentCoordinator.LoadTextAsync(
                    path,
                    PreviewService.LargeTextThresholdBytes,
                    ui.GetTextPreviewEncodingOverride(),
                    token).ConfigureAwait(true);
                if (ui.IsLatestRequest(requestId, path, token) && ui.IsViewerMode)
                {
                    _state.CurrentKind = PreviewKind.Text;
                    _state.DetectedEncodingLabel = text.EncodingLabel;
                    ui.ApplyTextPreview(text);
                    SetDisplayedPreview(path, PreviewKind.Text);
                    ui.ApplyViewerChromeState();
                }
                return;

            case PreviewKind.Markdown:
                await DelayOpenAsync(path, token).ConfigureAwait(true);
                TextPreviewContent markdownContent = await _contentCoordinator.LoadTextAsync(
                    path,
                    PreviewService.LargeTextThresholdBytes,
                    ui.GetTextPreviewEncodingOverride(),
                    token).ConfigureAwait(true);
                string markdown = markdownContent.Text;
                if (ui.IsLatestRequest(requestId, path, token) && ui.IsViewerMode)
                {
                    _state.CurrentKind = PreviewKind.Markdown;
                    _state.MarkdownSource = markdown;
                    _state.DetectedEncodingLabel = markdownContent.EncodingLabel;
                    ui.ApplyMarkdownPreview(
                        markdown,
                        path,
                        _settings.Value.Preview?.MarkdownViewerMode ?? MarkdownViewerMode.Rendered);
                    SetDisplayedPreview(path, PreviewKind.Markdown);
                    ui.ApplyViewerChromeState();
                }
                return;

            case PreviewKind.CsvTsv:
                await DelayOpenAsync(path, token).ConfigureAwait(true);
                if (ui.IsSearchHitPreviewPending(path))
                {
                    TextPreviewContent rawText = await _contentCoordinator.LoadTextAsync(
                        path,
                        PreviewService.LargeTextThresholdBytes,
                        ui.GetTextPreviewEncodingOverride(),
                        token).ConfigureAwait(true);
                    if (ui.IsLatestRequest(requestId, path, token) && ui.IsViewerMode)
                    {
                        _state.CurrentKind = PreviewKind.Text;
                        _state.DetectedEncodingLabel = rawText.EncodingLabel;
                        ui.ApplyTextPreview(rawText);
                        SetDisplayedPreview(path, PreviewKind.Text);
                        ui.ApplyViewerChromeState();
                    }
                    return;
                }
                DelimitedTextTable table = await _contentCoordinator.LoadDelimitedAsync(
                    path,
                    PreviewService.LargeTextThresholdBytes,
                    ui.GetTextPreviewEncodingOverride(),
                    token).ConfigureAwait(true);
                if (ui.IsLatestRequest(requestId, path, token) && ui.IsViewerMode)
                {
                    _state.CurrentKind = PreviewKind.CsvTsv;
                    _state.DetectedEncodingLabel = table.EncodingLabel;
                    ui.ApplyDelimitedPreview(table);
                    SetDisplayedPreview(path, PreviewKind.CsvTsv);
                    ui.ApplyViewerChromeState();
                }
                return;

            case PreviewKind.Sqlite:
                await DelayOpenAsync(path, token).ConfigureAwait(true);
                string sqlite = await _contentCoordinator.LoadSqliteAsync(path, token).ConfigureAwait(true);
                if (ui.IsLatestRequest(requestId, path, token) && ui.IsViewerMode)
                {
                    _state.CurrentKind = PreviewKind.Sqlite;
                    _state.DetectedEncodingLabel = "SQLite";
                    ui.ApplySqlitePreview(sqlite);
                    ClearDisplayedPreview();
                }
                return;

            case PreviewKind.LargeText:
                await ApplyLargeTextAsync(path, probe, requestId, token, ui).ConfigureAwait(true);
                return;

            case PreviewKind.Binary:
                await DelayOpenAsync(path, token).ConfigureAwait(true);
                string dump = await _contentCoordinator.LoadBinaryDumpAsync(path, token).ConfigureAwait(true);
                if (ui.IsLatestRequest(requestId, path, token))
                {
                    _state.CurrentKind = PreviewKind.Binary;
                    ui.ApplyBinaryPreview(dump);
                    ClearDisplayedPreview();
                }
                return;
        }
    }

    private async Task ApplyLargeTextAsync(
        string path,
        TextPreviewProbeResult? probe,
        int requestId,
        CancellationToken token,
        IViewerPreviewUiPort ui)
    {
        if (!ui.IsViewerMode)
        {
            return;
        }

        var state = new LargeFilePreviewState
        {
            FilePath = path,
            IsIndexing = true
        };
        _state.LargeFileState = state;
        _state.CurrentKind = PreviewKind.LargeText;
        ui.BeginLargeTextPreview(state);
        SetDisplayedPreview(path, PreviewKind.LargeText);
        ui.ApplyViewerChromeState();

        await DelayOpenAsync(path, token).ConfigureAwait(true);
        TextPreviewProbeResult detected = probe
            ?? await Task.Run(() => PreviewService.ProbeTextPreview(path), token).ConfigureAwait(true);
        TextPreviewEncodingOverride encodingOverride = ui.GetTextPreviewEncodingOverride();
        (state.DetectedEncoding, state.DetectedEncodingLabel) = ResolveLargeTextEncoding(detected, encodingOverride);
        state.HasBom = detected.HasBom;
        state.IsBinaryLike = detected.IsBinaryLike;
        state.IsLongLineDetected = detected.HasLongLine;

        if (!ui.IsLatestRequest(requestId, path, token) || !ui.IsViewerMode)
        {
            return;
        }

        if (state.IsBinaryLike)
        {
            ClearPreview(ui, "LargeText対象外: binary-like file", requestId);
            ui.ApplyViewerStatus("LargeText binary-like guard");
            ui.ShowStatusMessage("LargeText対象外: binary-like file を検出しました。");
            return;
        }

        if (state.IsEncodingUnsupportedForLargeText)
        {
            ClearPreview(ui, $"LargeText未対応: {state.DetectedEncodingLabel}", requestId);
            ui.ApplyViewerStatus("LargeText unsupported encoding guard");
            ui.ShowStatusMessage($"LargeText未対応: {state.DetectedEncodingLabel}");
            return;
        }

        await LargeFileLineReaderService.ReadFirstLinesQuicklyAsync(
            state,
            ui.VisibleLineCount * 2,
            token).ConfigureAwait(true);

        if (ui.IsLatestRequest(requestId, path, token) && ui.IsViewerMode)
        {
            await ui.ApplyLargeTextInitialDisplayAsync(state, requestId, token).ConfigureAwait(true);
        }
    }

    private static (System.Text.Encoding Encoding, string Label) ResolveLargeTextEncoding(
        TextPreviewProbeResult detected,
        TextPreviewEncodingOverride encodingOverride)
    {
        if (encodingOverride == TextPreviewEncodingOverride.Auto)
        {
            return (detected.Encoding, TextPreviewContentService.GetAutoEncodingLabel(detected));
        }

        if (encodingOverride == TextPreviewEncodingOverride.Utf8) return (new System.Text.UTF8Encoding(false, false), "UTF-8 (manual)");
        if (encodingOverride == TextPreviewEncodingOverride.Utf16Le) return (new System.Text.UnicodeEncoding(false, false, false), "UTF-16 LE (manual)");
        if (encodingOverride == TextPreviewEncodingOverride.Utf16Be) return (new System.Text.UnicodeEncoding(true, false, false), "UTF-16 BE (manual)");

        int codePage = encodingOverride switch
        {
            TextPreviewEncodingOverride.ShiftJis => TextEncodingCatalog.Cp932,
            TextPreviewEncodingOverride.Windows1252 => TextEncodingCatalog.Windows1252,
            TextPreviewEncodingOverride.Windows1251 => TextEncodingCatalog.Windows1251,
            TextPreviewEncodingOverride.Gbk => TextEncodingCatalog.Gbk,
            TextPreviewEncodingOverride.Gb18030 => TextEncodingCatalog.Gb18030,
            TextPreviewEncodingOverride.Big5 => TextEncodingCatalog.Big5,
            TextPreviewEncodingOverride.Cp949 => TextEncodingCatalog.Cp949,
            _ => throw new ArgumentOutOfRangeException(nameof(encodingOverride))
        };
        return (TextEncodingCatalog.GetCodePage(codePage, strict: false), $"{TextEncodingCatalog.DisplayName(codePage)} (manual)");
    }

    private Task DelayOpenAsync(string path, CancellationToken token)
    {
        return _diagnosticDelayService.DelayAsync(
            "PreviewOpen",
            path,
            _diagnosticDelayService.PreviewOpenDelayMs,
            token);
    }

    private void ClearPreview(IViewerPreviewUiPort ui, string message, int requestId)
    {
        ClearDisplayedPreview();
        ui.ClearPreview(message, requestId);
    }

    private void SetDisplayedPreview(string? path, PreviewKind kind)
    {
        _state.DisplayedPreviewTarget = path;
        _state.DisplayedPreviewKind = path == null ? PreviewKind.None : kind;
    }

    private void ClearDisplayedPreview() => SetDisplayedPreview(null, PreviewKind.None);
}
