using MidFD.FileOperationHelperProtocol;
using MidFD.Dialogs;
using MidFD.Models;
using MidFD.Runtime;

namespace MidFD.Services;

internal sealed record LinkOperationPreparationResult(
    LinkOperationPlan Plan,
    HashSet<string> ExcludedSources,
    HashSet<string> SuccessfulSources,
    HashSet<string> SuccessfulTopLevelSources,
    HashSet<string> PartialTopLevelSources,
    int SkipCount,
    int FailCount,
    bool Canceled,
    IReadOnlyList<LinkCreatedParent>? CreatedParents = null,
    Exception? CommunicationFailure = null,
    string? HelperExitFailureMessage = null,
    bool HelperMayHaveMutated = false,
    IReadOnlyList<LinkOperationPlanItem>? SubmittedItems = null,
    IReadOnlyDictionary<string, ElevatedLinkCopyResult>? ResultsBySource = null,
    IReadOnlySet<string>? ExplicitlySkippedSources = null);

internal sealed record LinkCreatedParent(
    string Path,
    FileOperationDirectoryIdentity Identity,
    TransferFileSnapshot? Snapshot = null);

internal static class LinkOperationPreparationService
{
    public static List<LinkCreatedParent> EnsureDestinationParents(
        LinkOperationPlan plan,
        Action<LinkCreatedParent>? onCreated = null,
        Action<LinkCreatedParent>? onCleaned = null)
    {
        var created = new List<LinkCreatedParent>();
        try
        {
            foreach (string? parent in plan.Items
                         .Select(item => Path.GetDirectoryName(item.DestinationPath))
                         .Where(path => !string.IsNullOrWhiteSpace(path))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var missing = new Stack<string>();
                string? current = parent;
                while (!string.IsNullOrWhiteSpace(current) && !Directory.Exists(current))
                {
                    missing.Push(current);
                    current = Path.GetDirectoryName(current);
                }
                while (missing.Count > 0)
                {
                    string path = missing.Pop();
                    Directory.CreateDirectory(path);
                    try
                    {
                        TransferFileSnapshot snapshot = TransferExecutionPort.CaptureTransferDirectoryIdentity(path);
                        var createdParent = new LinkCreatedParent(
                            Path.GetFullPath(path),
                            new FileOperationDirectoryIdentity(
                                snapshot.VolumeSerialNumber,
                                snapshot.FileIndex,
                                snapshot.CreationUtcTicks,
                                snapshot.Attributes),
                            snapshot);
                        created.Add(createdParent);
                        onCreated?.Invoke(createdParent);
                    }
                    catch
                    {
                        // We cannot safely remove a directory whose object identity was not captured.
                        throw;
                    }
                }
            }
        }
        catch
        {
            CleanupCreatedParents(created, onCleaned);
            throw;
        }
        return created;
    }

    public static IReadOnlyList<LinkCreatedParent> CleanupCreatedParents(
        IEnumerable<LinkCreatedParent> parents,
        Action<LinkCreatedParent>? onCleaned = null)
    {
        var removed = new List<LinkCreatedParent>();
        foreach (LinkCreatedParent parent in parents.OrderByDescending(parent => parent.Path.Length))
        {
            bool deleted = false;
            try
            {
                if (Directory.Exists(parent.Path)
                    && !ReparsePointHelper.IsReparsePoint(parent.Path)
                    && TransferExecutionPort.TransferDirectoryObjectIdentityMatches(parent.Path, parent.Identity)
                    && !Directory.EnumerateFileSystemEntries(parent.Path).Any())
                {
                    Directory.Delete(parent.Path, false);
                    deleted = !Directory.Exists(parent.Path);
                }
            }
            catch { }
            if (deleted)
            {
                removed.Add(parent);
                onCleaned?.Invoke(parent);
            }
        }
        return removed;
    }

    public static IReadOnlyList<LinkOperationRoot> BuildCrossVolumeMoveRoots(IEnumerable<LinkOperationRoot> roots)
    {
        return roots
            .Where(root => !FileOperationService.HaveSameStorageRoot(root.SourcePath, root.DestinationPath))
            .ToList();
    }

    public static async Task<LinkOperationPreparationResult> PrepareAsync(
        IReadOnlyList<LinkOperationRoot> roots,
        bool allowHelper,
        Func<LinkOperationPlan, LinkOperationDecision> chooseDecision,
        Func<LinkOperationPlan, List<LinkCreatedParent>> ensureDestinationParents,
        Action<IEnumerable<LinkCreatedParent>> cleanupCreatedParents,
        Func<IReadOnlyList<ElevatedLinkCopyItem>, CancellationToken, Task<ElevatedLinkCopyResponse>> copyLinksAsync,
        string itemIdPrefix,
        CancellationToken cancellationToken,
        IReadOnlySet<string>? alreadyPreparedSuccessfulSources = null,
        IReadOnlySet<string>? alreadyExplicitlySkippedSources = null)
    {
        LinkOperationPlan plan = LinkOperationPlanService.BuildCopyPlan(roots);
        return await PreparePlanAsync(
            plan,
            allowHelper,
            chooseDecision,
            ensureDestinationParents,
            cleanupCreatedParents,
            copyLinksAsync,
            itemIdPrefix,
            cancellationToken,
            alreadyPreparedSuccessfulSources,
            alreadyExplicitlySkippedSources);
    }

    public static async Task<LinkOperationPreparationResult> PreparePlanAsync(
        LinkOperationPlan plan,
        bool allowHelper,
        Func<LinkOperationPlan, LinkOperationDecision> chooseDecision,
        Func<LinkOperationPlan, List<LinkCreatedParent>> ensureDestinationParents,
        Action<IEnumerable<LinkCreatedParent>> cleanupCreatedParents,
        Func<IReadOnlyList<ElevatedLinkCopyItem>, CancellationToken, Task<ElevatedLinkCopyResponse>> copyLinksAsync,
        string itemIdPrefix,
        CancellationToken cancellationToken,
        IReadOnlySet<string>? alreadyPreparedSuccessfulSources = null,
        IReadOnlySet<string>? alreadyExplicitlySkippedSources = null)
    {
        var priorSuccessfulItems = alreadyPreparedSuccessfulSources is null
            ? new List<LinkOperationPlanItem>()
            : plan.Items.Where(item => alreadyPreparedSuccessfulSources.Contains(item.SourcePath)).ToList();
        var successfulSources = priorSuccessfulItems
            .Select(item => item.SourcePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var successfulTopLevel = priorSuccessfulItems
            .Where(item => item.IsTopLevel)
            .Select(item => item.TopLevelSourcePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var explicitlySkippedSources = alreadyExplicitlySkippedSources is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : plan.Items.Where(item => alreadyExplicitlySkippedSources.Contains(item.SourcePath))
                .Select(item => item.SourcePath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var explicitlySkippedTopLevel = plan.Items
            .Where(item => explicitlySkippedSources.Contains(item.SourcePath))
            .Select(item => item.TopLevelSourcePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var partialTopLevel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var excluded = successfulSources.Concat(explicitlySkippedSources)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        LinkOperationPlan pendingPlan = new();
        foreach (LinkOperationPlanItem item in plan.Items)
        {
            if (!successfulSources.Contains(item.SourcePath)
                && !explicitlySkippedSources.Contains(item.SourcePath))
            {
                pendingPlan.Items.Add(item);
            }
        }

        if (pendingPlan.Items.Count == 0 || !allowHelper)
        {
            return new LinkOperationPreparationResult(
                plan,
                allowHelper ? excluded : new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                successfulSources,
                successfulTopLevel,
                partialTopLevel,
                explicitlySkippedTopLevel.Count,
                0,
                false,
                ExplicitlySkippedSources: explicitlySkippedSources);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return new LinkOperationPreparationResult(plan, excluded, successfulSources, successfulTopLevel, partialTopLevel,
                explicitlySkippedTopLevel.Count, 0, true, ExplicitlySkippedSources: explicitlySkippedSources);
        }

        LinkOperationDecision decision = chooseDecision(pendingPlan);
        if (decision == LinkOperationDecision.Cancel)
        {
            return new LinkOperationPreparationResult(plan, excluded, successfulSources, successfulTopLevel, partialTopLevel,
                explicitlySkippedTopLevel.Count, 0, true, ExplicitlySkippedSources: explicitlySkippedSources);
        }
        if (decision == LinkOperationDecision.Skip)
        {
            foreach (LinkOperationPlanItem item in pendingPlan.Items)
            {
                partialTopLevel.Add(item.TopLevelSourcePath);
                explicitlySkippedSources.Add(item.SourcePath);
                explicitlySkippedTopLevel.Add(item.TopLevelSourcePath);
                excluded.Add(item.SourcePath);
            }
            return new LinkOperationPreparationResult(
                plan,
                excluded,
                successfulSources,
                successfulTopLevel,
                partialTopLevel,
                explicitlySkippedTopLevel.Count,
                0,
                false,
                ExplicitlySkippedSources: explicitlySkippedSources);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return new LinkOperationPreparationResult(plan, excluded, successfulSources, successfulTopLevel, partialTopLevel,
                explicitlySkippedTopLevel.Count, 0, true, ExplicitlySkippedSources: explicitlySkippedSources);
        }

        List<LinkCreatedParent> createdParents = new();
        bool helperRequestStarted = false;
        IReadOnlyList<LinkOperationPlanItem> submittedItems = Array.Empty<LinkOperationPlanItem>();
        try
        {
            createdParents = ensureDestinationParents(pendingPlan);
            cancellationToken.ThrowIfCancellationRequested();
            var helperItems = pendingPlan.Items.Select((item, index) => new ElevatedLinkCopyItem
            {
                ItemId = $"{itemIdPrefix}-{index}",
                SourcePath = item.SourcePath,
                DestinationPath = item.DestinationPath,
                ExpectedKind = item.Kind.ToString()
            }).ToList();
            submittedItems = pendingPlan.Items.ToArray();
            helperRequestStarted = true;
            ElevatedLinkCopyResponse response = await copyLinksAsync(helperItems, cancellationToken);
            var byId = response.Results.ToDictionary(result => result.ItemId, StringComparer.Ordinal);
            var resultsBySource = new Dictionary<string, ElevatedLinkCopyResult>(StringComparer.OrdinalIgnoreCase);
            var succeededTopLevelThisAttempt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var notStartedTopLevelThisAttempt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in pendingPlan.Items.Select((item, index) => (item, index)))
            {
                ElevatedLinkCopyResult result = byId[$"{itemIdPrefix}-{pair.index}"];
                resultsBySource[pair.item.SourcePath] = result;
                if (result.Status == "success")
                {
                    successfulSources.Add(pair.item.SourcePath);
                    excluded.Add(pair.item.SourcePath);
                    if (pair.item.IsTopLevel)
                        succeededTopLevelThisAttempt.Add(pair.item.TopLevelSourcePath);
                }
                else if (result.Status == "not_started")
                {
                    notStartedTopLevelThisAttempt.Add(pair.item.TopLevelSourcePath);
                }
                else
                {
                    partialTopLevel.Add(pair.item.TopLevelSourcePath);
                }
            }
            foreach (string topLevelSource in succeededTopLevelThisAttempt)
            {
                if (!partialTopLevel.Contains(topLevelSource) && !notStartedTopLevelThisAttempt.Contains(topLevelSource))
                    successfulTopLevel.Add(topLevelSource);
            }
            foreach (string topLevelSource in notStartedTopLevelThisAttempt)
                successfulTopLevel.Remove(topLevelSource);

            return new LinkOperationPreparationResult(
                plan, excluded, successfulSources, successfulTopLevel, partialTopLevel,
                explicitlySkippedTopLevel.Count, partialTopLevel.Count, response.Canceled,
                createdParents,
                HelperExitFailureMessage: response.ParentSideFailureMessage,
                SubmittedItems: submittedItems,
                ResultsBySource: resultsBySource,
                ExplicitlySkippedSources: explicitlySkippedSources);
        }
        catch (ElevatedLinkCopyCanceledException)
        {
            cleanupCreatedParents(createdParents);
            var noMutationExclusions = plan.Items.Select(item => item.SourcePath)
                .Concat(excluded).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return new LinkOperationPreparationResult(plan, noMutationExclusions, successfulSources, successfulTopLevel, partialTopLevel,
                explicitlySkippedTopLevel.Count, 0, true, createdParents, SubmittedItems: submittedItems,
                ExplicitlySkippedSources: explicitlySkippedSources);
        }
        catch (ElevatedLinkCopyRequestNotSentException ex)
        {
            cleanupCreatedParents(createdParents);
            foreach (LinkOperationPlanItem item in plan.Items)
                partialTopLevel.Add(item.TopLevelSourcePath);
            return new LinkOperationPreparationResult(
                plan,
                excluded,
                successfulSources,
                successfulTopLevel,
                partialTopLevel,
                explicitlySkippedTopLevel.Count,
                Math.Max(1, partialTopLevel.Count),
                false,
                createdParents,
                ex,
                HelperMayHaveMutated: false,
                SubmittedItems: submittedItems,
                ExplicitlySkippedSources: explicitlySkippedSources);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cleanupCreatedParents(createdParents);
            var noMutationExclusions = plan.Items.Select(item => item.SourcePath)
                .Concat(excluded).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return new LinkOperationPreparationResult(plan, noMutationExclusions, successfulSources, successfulTopLevel, partialTopLevel,
                explicitlySkippedTopLevel.Count, 0, true, createdParents, SubmittedItems: submittedItems,
                ExplicitlySkippedSources: explicitlySkippedSources);
        }
        catch (Exception ex)
        {
            if (!helperRequestStarted)
            {
                cleanupCreatedParents(createdParents);
            }
            foreach (LinkOperationPlanItem item in plan.Items)
                partialTopLevel.Add(item.TopLevelSourcePath);
            return new LinkOperationPreparationResult(
                plan,
                excluded,
                successfulSources,
                successfulTopLevel,
                partialTopLevel,
                explicitlySkippedTopLevel.Count,
                Math.Max(1, partialTopLevel.Count),
                false,
                createdParents,
                ex,
                HelperMayHaveMutated: helperRequestStarted,
                SubmittedItems: submittedItems,
                ExplicitlySkippedSources: explicitlySkippedSources);
        }
    }
}
