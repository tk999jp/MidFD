using System.Collections.Generic;
using MidFD.Services;

namespace MidFD.Models;

internal enum UncServerShareListingPhase
{
    Loading,
    Loaded,
    Failed
}

internal sealed record UncServerShareListingState(
    string ServerRoot,
    long RequestGeneration,
    UncServerShareListingPhase Phase,
    IReadOnlyList<UncServerShareEntry> Shares,
    string? ErrorMessage);
