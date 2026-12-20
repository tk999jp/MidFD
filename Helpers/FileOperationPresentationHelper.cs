using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using MidFD.Runtime;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Helpers
{
    /// <summary>
    /// ファイル操作（コピー、移動、削除、リネーム等）における表示文言や入力バリデーションの組み立てを担当するヘルパー。
    /// UI コントロール（MessageBox 等）の表示自体は行わず、表示に必要な情報を生成する。
    /// </summary>
    public static class FileOperationPresentationHelper
    {
        public record DialogInfo(string Message, string Title, MessageBoxButtons Buttons, MessageBoxIcon Icon, MessageBoxDefaultButton DefaultButton);

        private static string GetOperationLabelOrDefault(string? operationNameOrLabel)
        {
            if (string.IsNullOrWhiteSpace(operationNameOrLabel))
            {
                return UiText.Get("application.file_operation.feedback.default_operation");
            }

            return operationNameOrLabel switch
            {
                "Copy" or "コピー" => GetOperationDisplayName("Copy"),
                "Move" or "移動" => GetOperationDisplayName("Move"),
                "Paste" or "貼り付け" => GetOperationDisplayName("Paste"),
                "Delete" or "削除" => GetOperationDisplayName("Delete"),
                "Rename" or "リネーム" => GetOperationDisplayName("Rename"),
                "Restore" or "復元" => GetOperationDisplayName("Restore"),
                "Pack" or "圧縮" => GetOperationDisplayName("Pack"),
                "Unpack" or "解凍" => GetOperationDisplayName("Unpack"),
                "archive 解凍" => GetOperationDisplayName("archive 解凍"),
                "属性 / 日時変更" => GetOperationDisplayName("属性 / 日時変更"),
                "CRC/SHA 計算" => GetOperationDisplayName("CRC/SHA 計算"),
                "完全削除" => GetOperationDisplayName("完全削除"),
                "管理ゴミ箱を空にする" => GetOperationDisplayName("管理ゴミ箱を空にする"),
                "処理" => UiText.Get("application.file_operation.feedback.default_operation"),
                "貼り付け(移動)" or "貼り付け（移動）" => GetPasteModeDisplayName(isCut: true),
                "貼り付け(コピー)" or "貼り付け（コピー）" => GetPasteModeDisplayName(isCut: false),
                _ => operationNameOrLabel
            };
        }

        public static string GetOperationDisplayName(string operationName)
        {
            return operationName switch
            {
                "Copy" or "コピー" => UiText.Get("application.file_operation.command.copy"),
                "Move" or "移動" => UiText.Get("application.file_operation.command.move"),
                "Paste" or "貼り付け" => UiText.Get("application.file_operation.command.paste"),
                "Delete" or "削除" => UiText.Get("application.file_operation.command.delete"),
                "PermanentlyDelete" or "完全削除" => UiText.Get("application.file_operation.command.permanent_delete"),
                "Rename" or "リネーム" => UiText.Get("application.file_operation.command.rename"),
                "Restore" or "復元" => UiText.Get("application.file_operation.command.restore"),
                "Pack" or "圧縮" => UiText.Get("application.file_operation.command.pack"),
                "Unpack" or "解凍" => UiText.Get("application.file_operation.command.unpack"),
                "Undo" => UiText.Get("application.file_operation.command.undo"),
                "Redo" => UiText.Get("application.file_operation.command.redo"),
                "CreateDirectory" or "フォルダ作成" => UiText.Get("application.file_operation.command.create_directory"),
                "CreateFile" or "ファイル作成" => UiText.Get("application.file_operation.command.create_file"),
                "ChangeAttributes" or "属性変更" => UiText.Get("application.file_operation.command.change_attributes"),
                "DragZIP" => UiText.Get("application.file_operation.command.drag_zip"),
                "Hash" or "CRC/SHA" => UiText.Get("application.file_operation.command.hash"),
                "archive 解凍" => UiText.Get("application.file_operation.operation.archive_extract"),
                "属性 / 日時変更" => UiText.Get("application.file_operation.error.operation.attributes_and_timestamps"),
                "CRC/SHA 計算" => UiText.Get("application.file_operation.operation.hash_calculation"),
                "EmptyManagedTrash" or "管理ゴミ箱を空にする" => UiText.Get("application.file_operation.command.empty_managed_trash"),
                "貼り付け(移動)" or "貼り付け（移動）" => GetPasteModeDisplayName(isCut: true),
                "貼り付け(コピー)" or "貼り付け（コピー）" => GetPasteModeDisplayName(isCut: false),
                "ExternalDropImport" or "ファイル取り込み" => UiText.Get("application.file_operation.command.import"),
                "CreateShortcut" or "ショートカット作成" => UiText.Get("application.file_operation.command.create_shortcut"),
                _ => UiText.Get("application.file_operation.command.generic")
            };
        }

        public static string GetUndoReadyMessage(string operationLabel, int successCount, int totalCount)
        {
            return successCount == totalCount
                ? $"{successCount} 件{operationLabel}しました。Ctrl+Z で元に戻せます。"
                : $"{successCount} 件{operationLabel}しました。Ctrl+Z で成功分を元に戻せます。";
        }

        public static FileOperationItemProgressKind ResolveItemProgressKind(string operationDisplayName)
        {
            return operationDisplayName switch
            {
                "Copy" or "コピー" or "貼り付け(コピー)" => FileOperationItemProgressKind.Copy,
                "Move" or "移動" or "貼り付け(移動)" => FileOperationItemProgressKind.Move,
                "Delete" or "削除" or "完全削除" => FileOperationItemProgressKind.Delete,
                "Restore" or "復元" => FileOperationItemProgressKind.Restore,
                "Pack" or "圧縮" => FileOperationItemProgressKind.Pack,
                _ => FileOperationItemProgressKind.Other
            };
        }

        public static string GetBusyBlockedMessage(string? operationLabel = null, bool canCancel = false, bool isCancelRequested = false)
        {
            if (isCancelRequested)
            {
                return UiText.Get("application.file_operation.feedback.busy_cancel_requested");
            }

            return UiText.Get(canCancel
                ? "application.file_operation.feedback.busy_cancelable"
                : "application.file_operation.feedback.busy_blocked");
        }

        public static string GetCancelRequestedMessage(string operationLabel = "処理")
        {
            return UiText.Format(
                "application.file_operation.feedback.cancel_requested",
                GetOperationLabelOrDefault(operationLabel));
        }

        public static string GetOperationStartingMessage(string operationName, int totalCount, string? destinationDirectory = null)
        {
            string action = GetOperationLabelOrDefault(operationName);
            bool hasCount = totalCount > 0;
            bool hasDestination = !string.IsNullOrWhiteSpace(destinationDirectory);
            string key = (hasCount, hasDestination) switch
            {
                (true, true) => "application.file_operation.feedback.start_count_destination",
                (true, false) => "application.file_operation.feedback.start_count",
                (false, true) => "application.file_operation.feedback.start_destination",
                _ => "application.file_operation.feedback.start"
            };
            return hasCount && hasDestination
                ? UiText.Format(key, totalCount, action, destinationDirectory)
                : hasCount
                    ? UiText.Format(key, totalCount, action)
                    : hasDestination
                        ? UiText.Format(key, action, destinationDirectory)
                        : UiText.Format(key, action);
        }

        public static string GetOperationProgressMessage(string operationName, int processedCount, int totalCount, string currentFileName)
        {
            string action = GetOperationLabelOrDefault(operationName);
            return UiText.Format("application.file_operation.feedback.progress", action, processedCount, totalCount);
        }

        public static string GetPasteProgressMessage(bool isCut, int processedCount, int totalCount, string currentFileName)
        {
            string action = GetPasteModeDisplayName(isCut);
            return UiText.Format("application.file_operation.feedback.progress", action, processedCount, totalCount);
        }

        private static string GetPasteModeDisplayName(bool isCut)
            => UiText.Format(
                "application.file_operation.feedback.paste_mode",
                UiText.Get("application.file_operation.command.paste"),
                UiText.Get(isCut
                    ? "application.file_operation.command.move"
                    : "application.file_operation.command.copy"));

        public static string GetConflictConfirmationMessage(string operationName, string targetName)
        {
            string action = GetOperationLabelOrDefault(operationName);
            return $"{action}の確認中: {targetName}";
        }

        public static string GetSameDirectoryAliasCopyConfirmationMessage(string fileName, string suggestedName)
        {
            return $"別名コピー方法を確認中: {fileName} -> {suggestedName}";
        }

        public static FileOpExitStatus NormalizeExitStatus(
            FileOpExitStatus rawStatus,
            int successCount,
            int totalCount,
            int skipCount = 0,
            int failCount = 0)
        {
            if (rawStatus == FileOpExitStatus.Canceled)
            {
                return FileOpExitStatus.Canceled;
            }

            if (rawStatus == FileOpExitStatus.Error && successCount == 0 && skipCount == 0)
            {
                return FileOpExitStatus.Error;
            }

            if (successCount == 0 && skipCount > 0 && failCount == 0)
            {
                return FileOpExitStatus.Skipped;
            }

            if (failCount > 0 || skipCount > 0 || successCount < totalCount)
            {
                return successCount > 0 || skipCount > 0
                    ? FileOpExitStatus.PartialSuccess
                    : FileOpExitStatus.Error;
            }

            return rawStatus;
        }

        /// <summary>削除確認ダイアログの情報を生成する。</summary>
        public static DialogInfo GetDeleteConfirmation(SelectionResult selection, bool permanent)
        {
            string msg;
            if (!selection.IsMultiple)
            {
                string path = selection.FirstPath ?? "";
                string name = selection.FirstFileName ?? "";
                string typeStr = Directory.Exists(path)
                    ? UiText.Get("dialog.file_operation.delete_confirmation.type.directory")
                    : File.Exists(path)
                        ? UiText.Get("dialog.file_operation.delete_confirmation.type.file")
                        : string.Empty;

                msg = permanent
                    ? UiText.Format("dialog.file_operation.delete_confirmation.single.permanent", typeStr, name)
                    : UiText.Format("dialog.file_operation.delete_confirmation.single.recycle", typeStr, name);
            }
            else
            {
                string contextStr = selection.HasMarkedSelection
                    ? UiText.Get("dialog.file_operation.delete_confirmation.marked_context")
                    : string.Empty;
                msg = permanent
                    ? UiText.Format("dialog.file_operation.delete_confirmation.multiple.permanent", contextStr, selection.Count)
                    : UiText.Format("dialog.file_operation.delete_confirmation.multiple.recycle", contextStr, selection.Count);
            }

            return new DialogInfo(
                msg,
                UiText.Get(permanent
                    ? "application.file_operation.command.permanent_delete"
                    : "application.file_operation.command.delete"),
                MessageBoxButtons.YesNo,
                permanent ? MessageBoxIcon.Warning : MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2
            );
        }

        public static string? GetSelectionSummaryText(SelectionResult selection)
        {
            if (selection.Count <= 1)
            {
                return null;
            }

            string firstName = selection.FirstFileName ?? UiText.Get("common.unknown");
            return UiText.Format("dialog.file_operation.selection_summary", selection.Count, firstName);
        }

        public static string? GetSelectionOutsideCurrentDirectoryWarning(SelectionResult selection, string? currentPath)
        {
            if (selection.Count == 0 || string.IsNullOrWhiteSpace(currentPath))
            {
                return null;
            }

            string currentDir = NavigationService.NormalizeDirectoryForCompare(currentPath);
            int outsideCount = selection.FullPaths.Count(path =>
                !string.Equals(
                    NavigationService.NormalizeDirectoryForCompare(Path.GetDirectoryName(path) ?? string.Empty),
                    currentDir,
                    StringComparison.OrdinalIgnoreCase));

            if (outsideCount <= 0)
            {
                return null;
            }

            return outsideCount == 1
                ? UiText.Get("dialog.file_operation.outside_current_directory_warning_single")
                : UiText.Format("dialog.file_operation.outside_current_directory_warning", outsideCount);
        }

        /// <summary>リネーム入力プロンプトのメッセージを生成する。</summary>
        public static string GetRenamePrompt(SelectionResult selection, string defaultName, int currentSuccess)
        {
            if (selection.IsMultiple)
            {
                return UiText.Format("dialog.rename_entry.multiple_prompt", currentSuccess + 1, selection.Count, defaultName);
            }
            return UiText.Get("dialog.rename_entry.single_prompt");
        }

        /// <summary>コピー/移動先パスのバリデーションメッセージを生成する。</summary>
        /// <returns>エラーがある場合はメッセージ、問題なければ null。</returns>
        public static string? GetDestinationPathErrorMessage(
            string input,
            string currentPath,
            string destDirNormalized,
            string operationName)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;

            string operationLabel = operationName switch
            {
                "Move" or "移動" => UiText.Get("application.file_operation.action.move"),
                "Copy" or "コピー" => UiText.Get("application.file_operation.action.copy"),
                _ => operationName
            };
            if (!Path.IsPathRooted(destDirNormalized) && destDirNormalized != currentPath)
            {
                return UiText.Format(
                    "application.file_operation.destination.invalid_path",
                    operationLabel,
                    destDirNormalized);
            }

            if ((string.Equals(operationName, "Move", StringComparison.Ordinal)
                    || string.Equals(operationName, "移動", StringComparison.Ordinal))
                && string.Equals(
                    NavigationService.NormalizeDirectoryForCompare(destDirNormalized),
                    NavigationService.NormalizeDirectoryForCompare(currentPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                return UiText.Get("application.file_operation.destination.same_as_source");
            }

            return null;
        }

        internal static string? GetDestinationPathErrorMessage(
            string input,
            string currentPath,
            string destDirNormalized,
            FileOperationCommandKind operationKind)
        {
            if (string.IsNullOrWhiteSpace(input)) return null; // キャンセル扱い用

            // NormalizeDestinationDirectory が異常時に元のパスを返すため、ここで改めてチェック
            // _currentPathは常に絶対パスなので、相対パスが返ってきたら不正
            if (!Path.IsPathRooted(destDirNormalized) && destDirNormalized != currentPath)
            {
                return UiText.Format(
                    "application.file_operation.destination.invalid_path",
                    UiText.Get(operationKind == FileOperationCommandKind.Move
                        ? "application.file_operation.action.move"
                        : "application.file_operation.action.copy"),
                    destDirNormalized);
            }

            if (operationKind == FileOperationCommandKind.Move && string.Equals(
                NavigationService.NormalizeDirectoryForCompare(destDirNormalized),
                NavigationService.NormalizeDirectoryForCompare(currentPath),
                StringComparison.OrdinalIgnoreCase))
            {
                return UiText.Get("application.file_operation.destination.same_as_source");
            }

            return null;
        }

        /// <summary>上書き確認メッセージを生成する。</summary>
        public static string GetOverwriteConfirmationMessage(string fileName)
        {
            return UiText.Format("dialog.file_operation.overwrite_confirmation", fileName);
        }

        /// <summary>ディレクトリ作成確認メッセージを生成する。</summary>
        public static string GetCreateDirectoryConfirmationMessage(string dirPath)
        {
            return UiText.Format("dialog.file_operation.create_directory_confirmation", dirPath);
        }
        
        /// <summary>ファイル操作終了時のステータスメッセージを生成する。</summary>
        public static string GetOperationResultStatusMessage(string operationName, int successCount, string? destDir = null)
        {
            string action = GetOperationDisplayName(operationName);
            string suffix = !string.IsNullOrEmpty(destDir)
                ? UiText.Format("application.file_operation.result.destination_suffix", destDir)
                : string.Empty;
            return UiText.Format(
                "application.file_operation.result.success",
                successCount,
                action,
                string.Empty,
                suffix).Trim();
        }

        public static string GetOperationResultStatusMessage(FileOperationResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));

            if (!string.IsNullOrWhiteSpace(result.PresentationCustomMessage))
            {
                return result.PresentationCustomMessage;
            }
            if (!string.IsNullOrWhiteSpace(result.CustomMessage))
            {
                return result.CustomMessage;
            }

            string action = GetOperationDisplayName(result.OperationName);
            string countBreakdown = BuildCountBreakdown(result);

            switch (result.ExitStatus)
            {
                case FileOpExitStatus.Success:
                    {
                        string suffix = string.IsNullOrWhiteSpace(result.DestinationDir)
                            ? string.Empty
                            : UiText.Format("application.file_operation.result.destination_suffix", result.DestinationDir);
                        return UiText.Format(
                            "application.file_operation.result.success",
                            result.SuccessCount,
                            action,
                            countBreakdown,
                            suffix).Trim();
                    }

                case FileOpExitStatus.PartialSuccess:
                    {
                        string moveRetention = result.OperationName == "Move" && result.SuccessCount < result.TotalCount
                            ? UiText.Get("application.file_operation.move_incomplete_source_retained")
                            : string.Empty;
                        return UiText.Format(
                            "application.file_operation.result.partial",
                            result.SuccessCount,
                            result.TotalCount,
                            action,
                            countBreakdown,
                            moveRetention).Trim();
                    }

                case FileOpExitStatus.Skipped:
                    return UiText.Format("application.file_operation.result.skipped", action, countBreakdown).Trim();

                case FileOpExitStatus.Canceled:
                    {
                        string breakdown = result.ProcessedCount > 0 ? countBreakdown : string.Empty;
                        string moveRetention = result.OperationName == "Move" && result.SuccessCount < result.TotalCount
                            ? UiText.Get("application.file_operation.move_incomplete_source_retained")
                            : string.Empty;
                        return UiText.Format("application.file_operation.result.canceled", action, breakdown, moveRetention).Trim();
                    }

                default:
                    return result.SuccessCount > 0
                        ? UiText.Format(
                            "application.file_operation.result.error_stopped",
                            result.SuccessCount,
                            result.TotalCount,
                            action,
                            countBreakdown).Trim()
                        : UiText.Format("application.file_operation.result.failed", action, countBreakdown).Trim();
            }
        }

        public static string GetOperationResultLogMessage(FileOperationResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));

            string action = result.OperationName switch
            {
                "Copy" => "コピー",
                "Move" => "移動",
                "Paste" => "貼り付け",
                "Delete" => "削除",
                "Rename" => "リネーム",
                "Restore" or "復元" => "復元",
                _ => "処理"
            };
            var parts = new[]
            {
                result.SuccessCount > 0 ? $"{result.SuccessCount} 件完了" : null,
                result.SkipCount > 0 ? $"{result.SkipCount} 件スキップ" : null,
                result.FailCount > 0 ? $"{result.FailCount} 件失敗" : null
            }
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToArray();
            string countBreakdown = parts.Length == 0 ? string.Empty : $"({string.Join(", ", parts)})";

            switch (result.ExitStatus)
            {
                case FileOpExitStatus.Success:
                    {
                        string suffix = string.IsNullOrWhiteSpace(result.DestinationDir)
                            ? string.Empty
                            : $" / 先: {result.DestinationDir}";
                        return $"{result.SuccessCount} 件の{action}が完了しました。{countBreakdown}{suffix}".Trim();
                    }
                case FileOpExitStatus.PartialSuccess:
                    {
                        string message = $"{result.SuccessCount}/{result.TotalCount} 件の{action}が完了しました。{countBreakdown}";
                        if (result.OperationName == "Move" && result.SuccessCount < result.TotalCount)
                        {
                            message += " / 未完了のため一部項目は移動元に残りました。";
                        }
                        return message.Trim();
                    }
                case FileOpExitStatus.Skipped:
                    return $"{action}対象はすべてスキップしました。{countBreakdown}".Trim();
                case FileOpExitStatus.Canceled:
                    {
                        string message = $"{action}を中断しました。";
                        if (result.ProcessedCount > 0)
                        {
                            message += countBreakdown;
                        }
                        if (result.OperationName == "Move" && result.SuccessCount < result.TotalCount)
                        {
                            message += " / 未完了のため一部項目は移動元に残りました。";
                        }
                        return message.Trim();
                    }
                default:
                    return result.SuccessCount > 0
                        ? $"{result.SuccessCount}/{result.TotalCount} 件の{action}後にエラーで停止しました。{countBreakdown}".Trim()
                        : $"{action}に失敗しました。{countBreakdown}".Trim();
            }
        }

        /// <summary>貼り付け操作（コピー/移動）の詳細な結果メッセージを生成する。</summary>
        public static string GetPasteResultStatusMessage(int successCount, int skipCount, int failCount, bool isCut)
        {
            string opMode = isCut ? "貼り付け(移動)" : "貼り付け(コピー)";
            string resultMsg = $"{successCount} 件の{opMode}完了";
            if (skipCount > 0 || failCount > 0)
            {
                resultMsg += $" ({skipCount} 件スキップ, {failCount} 件失敗)";
            }
            return resultMsg;
        }

        /// <summary>
        /// Paste 統合フェーズ向けに、FileOperationResult から貼り付け結果メッセージを生成する。
        /// 今回は MainForm の実行フローへは未統合で、文言生成の受け皿のみ提供する。
        /// </summary>
        public static string GetPasteResultStatusMessage(FileOperationResult result, bool isCut)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            return GetPasteResultStatusMessage(result.SuccessCount, result.SkipCount, result.FailCount, isCut);
        }

        public static string GetPasteResultStatusMessage(
            FileOperationResult result,
            bool isCut,
            int renamedCount,
            string? firstRenamedName,
            bool preserveClipboardOnIncomplete)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));

            string opMode = isCut ? "貼り付け(移動)" : "貼り付け(コピー)";
            string detail = BuildCountBreakdown(result);
            string message = result.ExitStatus switch
            {
                FileOpExitStatus.Success => $"{result.SuccessCount} 件の{opMode}が完了しました。{detail}".Trim(),
                FileOpExitStatus.PartialSuccess => $"{result.SuccessCount}/{result.TotalCount} 件の{opMode}が完了しました。{detail}".Trim(),
                FileOpExitStatus.Skipped => $"{opMode}対象はすべてスキップしました。{detail}".Trim(),
                FileOpExitStatus.Canceled => $"{opMode}を中断しました。{detail}".Trim(),
                _ => result.SuccessCount > 0
                    ? $"{result.SuccessCount}/{result.TotalCount} 件の{opMode}後にエラーで停止しました。{detail}".Trim()
                    : $"{opMode}に失敗しました。{detail}".Trim()
            };

            if (renamedCount > 0)
            {
                message += renamedCount == 1 && !string.IsNullOrWhiteSpace(firstRenamedName)
                    ? $" / 同名ファイルがあったため別名保存: {firstRenamedName}"
                    : $" / 同名ファイルがあったため別名保存 {renamedCount} 件";
            }

            if (isCut && preserveClipboardOnIncomplete &&
                (result.ExitStatus == FileOpExitStatus.Canceled || result.ExitStatus == FileOpExitStatus.PartialSuccess))
            {
                message += " / 未完了のため切り取り情報は保持しました";
            }

            return message.Trim();
        }

        public static string GetDeleteResultStatusMessage(FileOperationResult result, bool permanent, bool canUndo = false)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));

            string action = permanent ? "完全削除" : "削除";
            string completed = permanent ? "完全に削除" : "削除";
            string detail = BuildCountBreakdown(result);
            string undoHint = !permanent && canUndo && result.SuccessCount > 0
                ? result.SuccessCount == result.TotalCount
                    ? " Ctrl+Z で元に戻せます。"
                    : " Ctrl+Z で成功分を元に戻せます。"
                : string.Empty;

            return result.ExitStatus switch
            {
                FileOpExitStatus.Success => $"{result.SuccessCount} 件を{completed}しました。{undoHint}".Trim(),
                FileOpExitStatus.PartialSuccess => result.SuccessCount > 0
                    ? $"{result.SuccessCount}/{result.TotalCount} 件を{completed}したところで停止しました。{detail}{undoHint}".Trim()
                    : $"{action}に失敗しました。{detail}".Trim(),
                FileOpExitStatus.Canceled => result.ProcessedCount > 0
                    ? $"{result.SuccessCount} 件を{completed}したところで中断しました。{detail}{undoHint}".Trim()
                    : $"{action}はキャンセルされました。",
                FileOpExitStatus.Skipped => $"{action}対象はすべてスキップしました。{detail}".Trim(),
                _ => result.SuccessCount > 0
                    ? $"{result.SuccessCount}/{result.TotalCount} 件の{action}後にエラーで停止しました。{detail}{undoHint}".Trim()
                    : $"{action}に失敗しました。{detail}".Trim()
            };
        }

        public static string GetDeleteResultPresentationMessage(FileOperationResult result, bool permanent, bool canUndo = false)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));

            string action = UiText.Get(permanent
                ? "application.file_operation.delete_result.action.permanent_delete"
                : "application.file_operation.delete_result.action.delete");
            string completed = UiText.Get(permanent
                ? "application.file_operation.delete_result.completed.permanent_delete"
                : "application.file_operation.delete_result.completed.delete");
            string detail = BuildCountBreakdown(result);
            string undoHint = !permanent && canUndo && result.SuccessCount > 0
                ? UiText.Get(result.SuccessCount == result.TotalCount
                    ? "application.file_operation.delete_result.undo_hint_full"
                    : "application.file_operation.delete_result.undo_hint_partial")
                : string.Empty;

            return result.ExitStatus switch
            {
                FileOpExitStatus.Success => UiText.Format(
                    "application.file_operation.delete_result.success",
                    result.SuccessCount,
                    completed,
                    undoHint).Trim(),
                FileOpExitStatus.PartialSuccess => result.SuccessCount > 0
                    ? UiText.Format(
                        "application.file_operation.delete_result.partial_stopped",
                        result.SuccessCount,
                        result.TotalCount,
                        completed,
                        detail,
                        undoHint).Trim()
                    : UiText.Format("application.file_operation.delete_result.failed", action, detail).Trim(),
                FileOpExitStatus.Canceled => result.ProcessedCount > 0
                    ? UiText.Format(
                        "application.file_operation.delete_result.canceled_after_items",
                        result.SuccessCount,
                        completed,
                        detail,
                        undoHint).Trim()
                    : UiText.Format("application.file_operation.delete_result.canceled", action).Trim(),
                FileOpExitStatus.Skipped => UiText.Format(
                    "application.file_operation.delete_result.skipped",
                    action,
                    detail).Trim(),
                _ => result.SuccessCount > 0
                    ? UiText.Format(
                        "application.file_operation.delete_result.error_stopped",
                        result.SuccessCount,
                        result.TotalCount,
                        action,
                        detail,
                        undoHint).Trim()
                    : UiText.Format("application.file_operation.delete_result.failed", action, detail).Trim()
            };
        }

        public static string GetRenameResultStatusMessage(FileOperationResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));

            string detail = BuildCountBreakdown(result, useNoChangeLabel: true);
            string undoHint = BuildRenameUndoHint(result);

            return result.ExitStatus switch
            {
                FileOpExitStatus.Success => $"{result.SuccessCount} 件リネームしました。{undoHint}".Trim(),
                FileOpExitStatus.PartialSuccess => result.FailCount > 0
                    ? $"{result.SuccessCount}/{result.TotalCount} 件リネームしたところで停止しました。{detail} {undoHint}".Trim()
                    : $"{result.SuccessCount}/{result.TotalCount} 件リネームしました。{detail} {undoHint}".Trim(),
                FileOpExitStatus.Canceled => result.SuccessCount > 0
                    ? $"{result.SuccessCount} 件リネームしたところで中断しました。{detail} {undoHint}".Trim()
                    : "リネームはキャンセルされました。",
                FileOpExitStatus.Skipped => "変更はありません。",
                _ => result.SuccessCount > 0
                    ? $"{result.SuccessCount}/{result.TotalCount} 件リネームしたところでエラーが発生しました。{detail} {undoHint}".Trim()
                    : "リネームに失敗しました。"
            };
        }

        public static string GetRenameResultPresentationMessage(FileOperationResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));

            string detail = BuildCountBreakdown(result, useNoChangeLabel: true);
            string undoHint = result.SuccessCount <= 0
                ? string.Empty
                : UiText.Get(result.SuccessCount == result.TotalCount
                    ? "application.file_operation.result.undo_hint_full"
                    : "application.file_operation.result.undo_hint_partial");
            return result.ExitStatus switch
            {
                FileOpExitStatus.Success => UiText.Format(
                    "application.file_operation.rename_result.success",
                    result.SuccessCount,
                    undoHint).Trim(),
                FileOpExitStatus.PartialSuccess => result.FailCount > 0
                    ? UiText.Format(
                        "application.file_operation.rename_result.partial_stopped",
                        result.SuccessCount,
                        result.TotalCount,
                        detail,
                        undoHint).Trim()
                    : UiText.Format(
                        "application.file_operation.rename_result.partial_completed",
                        result.SuccessCount,
                        result.TotalCount,
                        detail,
                        undoHint).Trim(),
                FileOpExitStatus.Canceled => result.SuccessCount > 0
                    ? UiText.Format(
                        "application.file_operation.rename_result.canceled_after_items",
                        result.SuccessCount,
                        detail,
                        undoHint).Trim()
                    : UiText.Get("application.file_operation.rename_result.canceled"),
                FileOpExitStatus.Skipped => UiText.Get("application.file_operation.rename_result.no_change"),
                _ => result.SuccessCount > 0
                    ? UiText.Format(
                        "application.file_operation.rename_result.error_stopped",
                        result.SuccessCount,
                        result.TotalCount,
                        detail,
                        undoHint).Trim()
                    : UiText.Get("application.file_operation.rename_result.failed")
            };
        }

        private static string BuildRenameUndoHint(FileOperationResult result)
        {
            if (result.SuccessCount <= 0)
            {
                return string.Empty;
            }

            return result.SuccessCount == result.TotalCount
                ? "Ctrl+Z で元に戻せます。"
                : "Ctrl+Z で成功分を元に戻せます。";
        }

        public static string BuildSelectionSummaryText(SelectionResult selection)
        {
            if (selection.Count == 0)
            {
                return UiText.Get("dialog.file_operation.selection_summary_empty");
            }

            string firstName = selection.FirstFileName ?? UiText.Get("common.unknown");
            return selection.Count == 1
                ? UiText.Format("dialog.file_operation.selection_summary_single", firstName)
                : UiText.Format("dialog.file_operation.selection_summary", selection.Count, firstName);
        }

        public static string? BuildSelectionOutsideCurrentDirectoryWarning(
            SelectionResult selection,
            string currentPath)
        {
            if (selection.Count == 0 || string.IsNullOrWhiteSpace(currentPath))
            {
                return null;
            }

            string currentDirectory = NavigationService.NormalizeDirectoryForCompare(currentPath);
            int outsideCount = selection.FullPaths.Count(path =>
                !string.Equals(
                    NavigationService.NormalizeDirectoryForCompare(Path.GetDirectoryName(path) ?? string.Empty),
                    currentDirectory,
                    StringComparison.OrdinalIgnoreCase));
            return outsideCount > 0
                ? outsideCount == 1
                    ? UiText.Get("dialog.file_operation.outside_current_directory_warning_single")
                    : UiText.Format("dialog.file_operation.outside_current_directory_warning", outsideCount)
                : null;
        }

        private static string BuildCountBreakdown(FileOperationResult result, bool useNoChangeLabel = false)
        {
            var parts = new List<string>();
            if (result.SuccessCount > 0)
            {
                parts.Add(UiText.Format("application.file_operation.count.completed", result.SuccessCount));
            }
            if (result.SkipCount > 0)
            {
                parts.Add(UiText.Format(
                    useNoChangeLabel
                        ? "application.file_operation.count.no_change"
                        : "application.file_operation.count.skipped",
                    result.SkipCount));
            }
            if (result.FailCount > 0)
            {
                parts.Add(UiText.Format("application.file_operation.count.failed", result.FailCount));
            }

            if (parts.Count == 0)
            {
                return string.Empty;
            }

            return UiText.Format("application.file_operation.count_breakdown", string.Join(", ", parts));
        }
    }
}
