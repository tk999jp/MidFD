namespace MidFD.Models;

public enum PackProgressPhase
{
    Preparing,
    Processing,
    Finalizing
}

/// <summary>現在のアーカイブ内の進捗と、処理済みアーカイブ数を別々に表す。</summary>
public sealed record PackProgress(
    PackProgressPhase Phase,
    string ArchiveName,
    double? Percent,
    int CompletedArchives,
    int TotalArchives,
    long? ProcessedBytes = null,
    long? TotalBytes = null);
