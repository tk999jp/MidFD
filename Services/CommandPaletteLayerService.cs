using System;
using System.Collections.Generic;
using System.Linq;
using MidFD.Commands;
using MidFD.Helpers;
using MidFD.Models;

namespace MidFD.Services;

internal static class CommandPaletteLayerService
{
    private static readonly ICommandPaletteLayerProvider[] Providers =
    {
        new QuickAccessLayerProvider(),
        new MarkSlotLayerProvider(),
        new ArchiveLayerProvider()
    };

    public static bool TryBuild(
        ICommandPaletteLayerHost host,
        FeatureGateService featureGate,
        CommandPaletteUsageState usageState,
        CommandPaletteLayerQuery query,
        out CommandPalettePresentation? presentation)
    {
        presentation = null;
        ICommandPaletteLayerProvider? provider = Providers.FirstOrDefault(item =>
            string.Equals(item.RootToken, query.RootToken, StringComparison.OrdinalIgnoreCase));

        if (provider == null)
        {
            return false;
        }

        return provider.TryBuild(host, featureGate, usageState, query, out presentation);
    }
}

internal interface ICommandPaletteLayerHost
{
    bool IsFileOperationBusy => false;
    bool CanQueueTransferRequests => false;
    bool HasActiveTransferTasks => false;
    string GetCurrentBrowserPath();
    QuickAccessStore GetQuickAccessStoreClone();
    IReadOnlyList<string> GetBackHistorySnapshot();
    IReadOnlyList<string> GetForwardHistorySnapshot();
    MarkSlotStore GetMarkSlotStoreClone();
    SelectionResult ResolveSelection();
    IReadOnlyDictionary<string, bool> GetPassiveSelectionPathKinds();
    bool ExecuteCommandFromUi(string commandId, CommandExecutionContext context);
    void ExecuteCommandFromUi(
        string commandId,
        CommandScope scope,
        string source,
        SelectionResult? selectionSnapshot = null,
        SevenZipHashAlgorithm? hashAlgorithm = null);
}

internal interface ICommandPaletteLayerProvider
{
    string RootToken { get; }

    bool TryBuild(
        ICommandPaletteLayerHost host,
        FeatureGateService featureGate,
        CommandPaletteUsageState usageState,
        CommandPaletteLayerQuery query,
        out CommandPalettePresentation? presentation);
}

internal static class CommandPaletteLayerQueryParser
{
    private static readonly HashSet<string> RootTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "Q",
        "M",
        "A"
    };

    public static CommandPaletteLayerQuery Parse(string? rawText)
    {
        string raw = rawText ?? string.Empty;
        bool hasTrailingWhitespace = raw.Length > 0 && char.IsWhiteSpace(raw[^1]);
        string normalized = raw.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return new CommandPaletteLayerQuery(string.Empty, string.Empty, Array.Empty<string>(), hasTrailingWhitespace);
        }

        string[] tokens = normalized
            .Split(new[] { ' ', '\t', '\u3000' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0 || !RootTokens.Contains(tokens[0]))
        {
            if (TryExpandCompactLayerTokens(normalized, out string[]? compactTokens))
            {
                return new CommandPaletteLayerQuery(normalized, compactTokens[0], compactTokens, hasTrailingWhitespace);
            }

            return new CommandPaletteLayerQuery(normalized, string.Empty, tokens, hasTrailingWhitespace);
        }

        return new CommandPaletteLayerQuery(normalized, tokens[0], tokens, hasTrailingWhitespace);
    }

    private static bool TryExpandCompactLayerTokens(string token, out string[] expandedTokens)
    {
        expandedTokens = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(token) || token.Length < 2)
        {
            return false;
        }

        char root = char.ToUpperInvariant(token[0]);
        string suffix = token[1..].Trim();
        if (string.IsNullOrWhiteSpace(suffix))
        {
            return false;
        }

        string normalizedSuffix = suffix.ToUpperInvariant();
        if (root == 'Q')
        {
            expandedTokens = normalizedSuffix switch
            {
                "1" => new[] { "Q", "1" },
                "R" => new[] { "Q", "R" },
                "H" => new[] { "Q", "H" },
                _ => Array.Empty<string>()
            };
        }
        else if (root == 'M')
        {
            expandedTokens = TryExpandMarkSlotTokens(normalizedSuffix);
        }
        else if (root == 'A')
        {
            expandedTokens = normalizedSuffix switch
            {
                "L" => new[] { "A", "L" },
                "T" => new[] { "A", "T" },
                "HCRC32" => new[] { "A", "H", "CRC32" },
                "HCRC64" => new[] { "A", "H", "CRC64" },
                "HSHA1" => new[] { "A", "H", "SHA1" },
                "HSHA256" => new[] { "A", "H", "SHA256" },
                "HALL" => new[] { "A", "H", "ALL" },
                _ => TryExpandArchiveHashAlias(normalizedSuffix)
            };
        }

        return expandedTokens.Length > 0;
    }

    private static string[] TryExpandMarkSlotTokens(string normalizedSuffix)
    {
        if (normalizedSuffix.All(char.IsDigit))
        {
            return new[] { "M", "R", normalizedSuffix };
        }

        if (normalizedSuffix.Length == 1)
        {
            return normalizedSuffix[0] switch
            {
                'R' => new[] { "M", "R" },
                'S' => new[] { "M", "S" },
                _ => Array.Empty<string>()
            };
        }

        if (normalizedSuffix[0] == 'R' && normalizedSuffix[1..].All(char.IsDigit))
        {
            return new[] { "M", "R", normalizedSuffix[1..] };
        }

        if (normalizedSuffix[0] == 'S' && normalizedSuffix[1..].All(char.IsDigit))
        {
            return new[] { "M", "S", normalizedSuffix[1..] };
        }

        return Array.Empty<string>();
    }

    private static string[] TryExpandArchiveHashAlias(string normalizedSuffix)
    {
        string suffix = normalizedSuffix;
        if (suffix.StartsWith("H", StringComparison.OrdinalIgnoreCase))
        {
            suffix = suffix[1..];
        }

        if (suffix.StartsWith("SHA", StringComparison.OrdinalIgnoreCase))
        {
            suffix = suffix[3..];
        }
        else if (string.Equals(suffix, "S", StringComparison.OrdinalIgnoreCase))
        {
            return new[] { "A", "H", "SHA" };
        }
        else if (suffix.StartsWith("S", StringComparison.OrdinalIgnoreCase))
        {
            suffix = suffix[1..];
        }

        if (string.IsNullOrWhiteSpace(suffix))
        {
            return new[] { "A", "H", "SHA" };
        }

        if (suffix == "1")
        {
            return new[] { "A", "H", "SHA1" };
        }

        if (suffix == "256")
        {
            return new[] { "A", "H", "SHA256" };
        }

        if (suffix == "ALL")
        {
            return new[] { "A", "H", "ALL" };
        }

        return Array.Empty<string>();
    }
}

internal sealed class QuickAccessLayerProvider : ICommandPaletteLayerProvider
{
    public string RootToken => "Q";

    public bool TryBuild(
        ICommandPaletteLayerHost host,
        FeatureGateService featureGate,
        CommandPaletteUsageState usageState,
        CommandPaletteLayerQuery query,
        out CommandPalettePresentation? presentation)
    {
        QuickAccessStore store = host.GetQuickAccessStoreClone();
        string currentPath = host.GetCurrentBrowserPath();
        IReadOnlyList<string> backHistory = host.GetBackHistorySnapshot();
        IReadOnlyList<string> forwardHistory = host.GetForwardHistorySnapshot();

        var commands = new List<CommandLauncherCommand>();
        AddQuickAccessEntries(commands, host, store.Bookmarks, "登録先", "B", currentPath);
        AddQuickAccessEntries(commands, host, store.Aliases, "登録先(タブ表示)", "A", currentPath);
        AddQuickAccessEntries(commands, host, store.Recents, "最近", "R", currentPath);
        AddQuickAccessEntries(
            commands,
            host,
            QuickAccessService.BuildHistoryEntries(backHistory, forwardHistory),
            "履歴",
            "H",
            currentPath);

        string status = commands.Count == 0
            ? UiText.Get("palette.layer.quickAccess.empty")
            : UiText.Get("palette.layer.quickAccess.root");

        presentation = CommandPalettePresentation.Layered(commands, status);
        return true;
    }

    private static void AddQuickAccessEntries(
        ICollection<CommandLauncherCommand> commands,
        ICommandPaletteLayerHost host,
        IReadOnlyList<QuickAccessEntry> entries,
        string scopeLabel,
        string scopeToken,
        string currentPath)
    {
        int index = 0;
        foreach (QuickAccessEntry entry in entries)
        {
            index++;
            string status = QuickAccessService.GetEntryStatusLabel(entry, currentPath);
            string displayStatus = ResolveQuickAccessStatus(status);
            string displayScopeLabel = scopeToken switch
            {
                "B" => UiText.Get("palette.layer.quickAccess.bookmark"),
                "A" => UiText.Get("palette.layer.quickAccess.alias"),
                "R" => UiText.Get("palette.layer.quickAccess.recent"),
                "H" => UiText.Get("palette.layer.quickAccess.history"),
                _ => scopeLabel
            };
            var executionContext = new CommandExecutionContext
            {
                Scope = CommandScope.Browser,
                Source = "CommandPalette.Layer.QuickAccess",
                BrowserQuickAccessEntry = new BrowserQuickAccessEntryCommandContext(entry)
            };
            bool allowedByBusyPolicy = CommandBusyPolicy.CanExecute(
                CommandIds.BrowserQuickAccessActivate,
                CommandBusyPolicy.GetBehavior(CommandIds.BrowserQuickAccessActivate, executionContext),
                host.IsFileOperationBusy,
                host.CanQueueTransferRequests,
                host.HasActiveTransferTasks);
            bool canExecute = allowedByBusyPolicy &&
                !string.IsNullOrWhiteSpace(entry.Path) &&
                !string.Equals(status, "見つからない", StringComparison.OrdinalIgnoreCase);
            string displayName = string.IsNullOrWhiteSpace(entry.DisplayName)
                ? QuickAccessService.CreateDisplayName(entry.Path)
                : entry.DisplayName;

            string searchText = string.Join(" ", new[]
            {
                "Q",
                scopeToken,
                index.ToString(),
                scopeLabel,
                displayScopeLabel,
                entry.DisplayName,
                entry.Path,
                status,
                displayStatus
            }.Where(text => !string.IsNullOrWhiteSpace(text)));

            commands.Add(new CommandLauncherCommand
            {
                Id = $"layer.quickaccess.{scopeToken.ToLowerInvariant()}.{index}",
                DisplayName = displayName,
                Description = string.IsNullOrWhiteSpace(status)
                    ? UiText.Get("palette.layer.quickAccess.move")
                    : displayStatus,
                SearchText = searchText,
                SecondaryText = entry.Path,
                LayerBadge = $"Q {index}",
                LayerKind = entry.Kind switch
                {
                    QuickAccessEntryKind.Bookmark => UiText.Get("palette.layer.quickAccess.bookmark"),
                    QuickAccessEntryKind.Alias => UiText.Get("palette.layer.quickAccess.alias"),
                    QuickAccessEntryKind.Recent => UiText.Get("palette.layer.quickAccess.recent"),
                    QuickAccessEntryKind.History => UiText.Get("palette.layer.quickAccess.history"),
                    _ => UiText.Get("palette.layer.quickAccess.category")
                },
                Category = "QuickAccess",
                CanExecute = canExecute ? null : () => false,
                NonExecutableMessage = canExecute
                    ? null
                    : !allowedByBusyPolicy
                        ? UiText.Get("palette.status.fileOperationBusy")
                        : string.IsNullOrWhiteSpace(entry.Path)
                            ? UiText.Get("palette.layer.quickAccess.destinationMissing")
                            : UiText.Get("palette.layer.quickAccess.destinationNotFound"),
                Execute = () => host.ExecuteCommandFromUi(CommandIds.BrowserQuickAccessActivate, new CommandExecutionContext
                {
                    Scope = CommandScope.Browser,
                    Source = "CommandPalette.Layer.QuickAccess",
                    BrowserQuickAccessEntry = new BrowserQuickAccessEntryCommandContext(entry)
                })
            });
        }
    }

    private static string ResolveQuickAccessStatus(string sourceStatus)
    {
        return sourceStatus switch
        {
            "現在地" => UiText.Get("palette.layer.quickAccess.currentLocation"),
            "進む候補" => UiText.Get("palette.layer.quickAccess.forwardCandidate"),
            "戻る候補" => UiText.Get("palette.layer.quickAccess.backCandidate"),
            "見つからない" => UiText.Get("palette.layer.quickAccess.notFound"),
            "移動可" => UiText.Get("palette.layer.quickAccess.available"),
            _ => sourceStatus
        };
    }
}

internal sealed class MarkSlotLayerProvider : ICommandPaletteLayerProvider
{
    public string RootToken => "M";

    public bool TryBuild(
        ICommandPaletteLayerHost host,
        FeatureGateService featureGate,
        CommandPaletteUsageState usageState,
        CommandPaletteLayerQuery query,
        out CommandPalettePresentation? presentation)
    {
        MarkSlotStore store = host.GetMarkSlotStoreClone();
        var commands = new List<CommandLauncherCommand>();
        bool showSaveCandidates = query.TailTokens.Count > 0 &&
            string.Equals(query.TailTokens[0], "S", StringComparison.OrdinalIgnoreCase);

        foreach (MarkSlotEntry slot in store.Slots.OrderBy(static slot => slot.SlotNumber))
        {
            if (showSaveCandidates)
            {
                commands.Add(BuildSaveCandidate(slot));
                continue;
            }

            string status = BuildSlotStatus(slot);
            string sourceStatus = BuildSlotStatus(slot, japanese: true);
            string searchText = string.Join(" ", new[]
            {
                "M",
                "R",
                slot.SlotNumber.ToString(),
                slot.DisplayName,
                status,
                sourceStatus,
                slot.SourceScope,
                slot.SourceCategoryName,
                slot.SourceTabDisplayName
            }.Where(text => !string.IsNullOrWhiteSpace(text)));

            commands.Add(new CommandLauncherCommand
            {
                Id = $"layer.markslot.restore.{slot.SlotNumber}",
                DisplayName = slot.DisplayName,
                Description = UiText.Get("palette.layer.markSlot.restore"),
                SearchText = searchText,
                SecondaryText = status,
                LayerBadge = $"M R {slot.SlotNumber}",
                LayerKind = $"Slot {slot.SlotNumber}",
                Category = "Mark",
                CanExecute = slot.SlotNumber > 0 && CommandBusyPolicy.CanMutateBrowserState(host.IsFileOperationBusy, host.HasActiveTransferTasks) ? null : () => false,
                NonExecutableMessage = host.IsFileOperationBusy && !host.HasActiveTransferTasks
                    ? UiText.Get("palette.status.fileOperationBusy")
                    : slot.SlotNumber > 0 ? null : UiText.Get("palette.layer.markSlot.cannotRestore"),
                Execute = () => host.ExecuteCommandFromUi(CommandIds.BrowserMarkSlotRestore, new CommandExecutionContext
                {
                    Scope = CommandScope.Browser,
                    Source = "CommandPalette.Layer.MarkSlot",
                    MarkSlotNumber = slot.SlotNumber
                })
            });
        }

        presentation = CommandPalettePresentation.Layered(
            commands,
            commands.Count == 0 ? UiText.Get("palette.layer.markSlot.empty") : UiText.Get("palette.layer.markSlot.root"));
        return true;
    }

    private static CommandLauncherCommand BuildSaveCandidate(MarkSlotEntry slot)
    {
        string status = BuildSaveSlotStatus(slot);
        string sourceStatus = BuildSaveSlotStatus(slot, japanese: true);
        return new CommandLauncherCommand
        {
            Id = $"layer.markslot.save.{slot.SlotNumber}",
            DisplayName = $"Slot {slot.SlotNumber}",
            Description = UiText.Get("palette.layer.markSlot.save"),
            SearchText = string.Join(" ", new[]
            {
                "M",
                "S",
                slot.SlotNumber.ToString(),
                "保存",
                "現在タブ",
                UiText.Get("palette.layer.markSlot.currentTab"),
                status,
                sourceStatus,
                slot.DisplayName,
                slot.SourceScope,
                slot.SourceCategoryName,
                slot.SourceTabDisplayName
            }.Where(text => !string.IsNullOrWhiteSpace(text))),
            SecondaryText = status,
            LayerBadge = $"M S {slot.SlotNumber}",
            LayerKind = $"Slot {slot.SlotNumber}",
            Category = "Mark",
            CanExecute = () => false,
            NonExecutableMessage = UiText.Get("palette.layer.markSlot.saveDeferred"),
            Execute = () => { }
        };
    }

    private static string BuildSaveSlotStatus(MarkSlotEntry slot, bool japanese = false)
    {
        string scopeKey = string.IsNullOrWhiteSpace(slot.SourceScope)
            ? "saveCandidate"
            : slot.SourceScope switch
            {
                MarkSlotSourceScopes.CurrentTab => "saveFromCurrentTab",
                MarkSlotSourceScopes.CurrentCategory => "saveFromCurrentCategory",
                MarkSlotSourceScopes.Workspace => "saveFromWorkspace",
                MarkSlotSourceScopes.SlotSetOperation => "saveFromSetOperation",
                _ => string.Empty
            };
        string scopeText = string.IsNullOrWhiteSpace(scopeKey)
            ? slot.SourceScope
            : UiText.Get($"palette.layer.markSlot.{scopeKey}");
        if (japanese)
        {
            scopeText = slot.SourceScope switch
            {
                MarkSlotSourceScopes.CurrentTab => "現在タブから保存",
                MarkSlotSourceScopes.CurrentCategory => "現在カテゴリから保存",
                MarkSlotSourceScopes.Workspace => "Workspaceから保存",
                MarkSlotSourceScopes.SlotSetOperation => "スロット演算から保存",
                _ => string.IsNullOrWhiteSpace(slot.SourceScope) ? "保存候補" : slot.SourceScope
            };
        }

        return japanese
            ? $"{scopeText} / Slot {slot.SlotNumber}"
            : UiText.Format("palette.layer.markSlot.saveStatus", scopeText, slot.SlotNumber);
    }

    private static string BuildSlotStatus(MarkSlotEntry slot, bool japanese = false)
    {
        string scopeKey = string.IsNullOrWhiteSpace(slot.SourceScope)
            ? "unsaved"
            : slot.SourceScope switch
            {
                MarkSlotSourceScopes.CurrentTab => "currentTab",
                MarkSlotSourceScopes.CurrentCategory => "currentCategory",
                MarkSlotSourceScopes.Workspace => "workspace",
                MarkSlotSourceScopes.SlotSetOperation => "setOperation",
                _ => string.Empty
            };
        string scopeText = string.IsNullOrWhiteSpace(scopeKey)
            ? slot.SourceScope
            : UiText.Get($"palette.layer.markSlot.{scopeKey}");
        if (japanese)
        {
            scopeText = slot.SourceScope switch
            {
                MarkSlotSourceScopes.CurrentTab => "現在タブ",
                MarkSlotSourceScopes.CurrentCategory => "現在カテゴリ",
                MarkSlotSourceScopes.Workspace => "Workspace",
                MarkSlotSourceScopes.SlotSetOperation => "スロット演算",
                _ => string.IsNullOrWhiteSpace(slot.SourceScope) ? "未保存" : slot.SourceScope
            };
        }

        return japanese
            ? $"{slot.Paths.Count}件 / {scopeText}"
            : UiText.Format("palette.layer.markSlot.restoreStatus", slot.Paths.Count, scopeText);
    }
}

internal sealed class ArchiveLayerProvider : ICommandPaletteLayerProvider
{
    public string RootToken => "A";

    public bool TryBuild(
        ICommandPaletteLayerHost host,
        FeatureGateService featureGate,
        CommandPaletteUsageState usageState,
        CommandPaletteLayerQuery query,
        out CommandPalettePresentation? presentation)
    {
        SelectionResult selection = host.ResolveSelection();
        BrowserPassiveSelectionFacts facts = BrowserPassiveSelectionFacts.Resolve(
            selection,
            host.GetPassiveSelectionPathKinds(),
            allowFileSystemFallback: false);
        var commands = new List<CommandLauncherCommand>();
        bool hasArchiveSelection = facts.HasArchiveSelection;
        bool hasHashableSelection = facts.HasHashableSelection;

        commands.Add(BuildListCommand(host, hasArchiveSelection, selection));
        commands.Add(BuildHashCommand(host, SevenZipHashAlgorithm.Sha256, hasHashableSelection, selection));
        commands.Add(BuildHashCommand(host, SevenZipHashAlgorithm.Crc32, hasHashableSelection, selection));
        commands.Add(BuildHashCommand(host, SevenZipHashAlgorithm.Sha1, hasHashableSelection, selection));
        commands.Add(BuildHashCommand(host, SevenZipHashAlgorithm.All, hasHashableSelection, selection));
        commands.Add(BuildDeferredTestCommand());

        presentation = CommandPalettePresentation.Layered(
            commands,
            commands.Count == 0
                ? UiText.Get("palette.layer.archive.empty")
                : UiText.Get("palette.layer.archive.root"));
        return true;
    }

    private static CommandLauncherCommand BuildListCommand(ICommandPaletteLayerHost host, bool canExecute, SelectionResult selection)
    {
        string path = selection.FirstPath ?? string.Empty;
        bool available = canExecute && CommandBusyPolicy.CanExecute(CommandBusyBehavior.Block, host.IsFileOperationBusy);
        string sourceStatus = available
            ? "一覧表示可"
            : host.IsFileOperationBusy ? "ファイル操作中は実行できません。" : BuildListUnavailableMessage(selection);
        string status = available
            ? UiText.Get("palette.layer.archive.listAvailable")
            : host.IsFileOperationBusy ? UiText.Get("palette.status.fileOperationBusy") : UiText.Get("palette.layer.archive.listUnavailable");
        return new CommandLauncherCommand
        {
            Id = "layer.archive.list",
            DisplayName = UiText.Get("palette.layer.archive.list"),
            Description = UiText.Get("palette.layer.archive.listDescription"),
            SearchText = string.Join(" ", new[] { "A", "L", "list", "archive", sourceStatus, status, path }.Where(text => !string.IsNullOrWhiteSpace(text))),
            SecondaryText = path,
            LayerBadge = "A L",
            LayerKind = "List",
            Category = "Archive",
            CanExecute = available ? null : () => false,
            NonExecutableMessage = available ? null : status,
            Execute = () => host.ExecuteCommandFromUi(CommandIds.ArchiveContentsOpen, new CommandExecutionContext
            {
                Scope = CommandScope.Browser,
                Source = "CommandPalette.Layer.ArchiveContents",
                ContextTargetPath = path
            })
        };
    }

    private static CommandLauncherCommand BuildHashCommand(
        ICommandPaletteLayerHost host,
        SevenZipHashAlgorithm algorithm,
        bool canExecute,
        SelectionResult selection)
    {
        string algorithmName = algorithm switch
        {
            SevenZipHashAlgorithm.Crc32 => "CRC32",
            SevenZipHashAlgorithm.Crc64 => "CRC64",
            SevenZipHashAlgorithm.Sha1 => "SHA1",
            SevenZipHashAlgorithm.Sha256 => "SHA256",
            SevenZipHashAlgorithm.All => "ALL",
            _ => "SHA256"
        };

        bool available = canExecute && CommandBusyPolicy.CanStartFileOperation(host.IsFileOperationBusy);
        string sourceStatus = available
            ? $"{algorithmName} 計算可"
            : host.IsFileOperationBusy ? "ファイル操作中は実行できません。" : BuildHashUnavailableMessage(selection);
        string status = available
            ? UiText.Format("palette.layer.archive.hashAvailable", algorithmName)
            : host.IsFileOperationBusy ? UiText.Get("palette.status.fileOperationBusy") : UiText.Get("palette.layer.archive.hashUnavailable");
        return new CommandLauncherCommand
        {
            Id = $"layer.archive.hash.{algorithmName.ToLowerInvariant()}",
            DisplayName = algorithmName,
            Description = "計算",
            SearchText = string.Join(" ", new[] { "A", "H", algorithmName, "hash", sourceStatus, status }.Where(text => !string.IsNullOrWhiteSpace(text))),
            SecondaryText = selection.Count > 0 ? UiText.Format("palette.layer.archive.itemCount", selection.Count) : string.Empty,
            LayerBadge = $"A H {algorithmName}",
            LayerKind = algorithmName,
            Category = "Archive",
            CanExecute = () => canExecute && CommandBusyPolicy.CanStartFileOperation(host.IsFileOperationBusy),
            NonExecutableMessage = canExecute ? null : BuildHashUnavailableMessage(selection),
            NonExecutableMessageProvider = () => host.IsFileOperationBusy
                ? UiText.Get("palette.status.fileOperationBusy")
                : null,
            Execute = () => host.ExecuteCommandFromUi(
                CommandIds.ArchiveHash,
                CommandScope.Browser,
                "CommandPalette.Layer.ArchiveHash",
                selection,
                hashAlgorithm: algorithm)
        };
    }

    private static CommandLauncherCommand BuildDeferredTestCommand()
    {
        return new CommandLauncherCommand
        {
            Id = "layer.archive.test",
            DisplayName = UiText.Get("palette.layer.archive.test"),
            Description = UiText.Get("palette.layer.archive.testDeferred"),
            SearchText = "A T test archive deferred 後続Phase対象",
            LayerBadge = "A T",
            LayerKind = "Test",
            Category = "Archive",
            CanExecute = () => false,
            NonExecutableMessage = UiText.Get("palette.layer.archive.testDeferredMessage"),
            Execute = () => { }
        };
    }

    private static string BuildListUnavailableMessage(SelectionResult selection)
    {
        _ = selection;
        return UiText.Get("palette.layer.archive.listUnavailable");
    }

    private static string BuildHashUnavailableMessage(SelectionResult selection)
    {
        _ = selection;
        return UiText.Get("palette.layer.archive.hashUnavailable");
    }

}
