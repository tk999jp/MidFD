namespace MidFD.Models;

public enum ContentSearchEncodingMode
{
    // Search Auto deliberately means BOM + strict UTF-8, matching ripgrep --encoding auto.
    // Legacy code pages are available as explicit choices so both backends keep identical semantics.
    Auto = 0,
    Utf8 = 1,
    ShiftJis = 2,
    Utf16Le = 3,
    Utf16Be = 4,
    Windows1252 = 5,
    Windows1251 = 6,
    Gbk = 7,
    Gb18030 = 8,
    Big5 = 9,
    Cp949 = 10
}

public enum ContentSearchBackendKind { Ripgrep, Internal }
public sealed record ContentSearchBackendInfo(ContentSearchBackendKind Kind, string DisplayName, string? Version = null)
{
    public static ContentSearchBackendInfo Internal { get; } = new(ContentSearchBackendKind.Internal, "内蔵検索");
}

public sealed record ContentSearchRequest(
    string RootPath,
    UnifiedFilterFindCriteria Criteria,
    ContentSearchEncodingMode Encoding = ContentSearchEncodingMode.Auto)
{
    public Action<ContentSearchBackendInfo>? BackendSelected { get; init; }
}

public sealed record ContentSearchBatch(IReadOnlyList<UnifiedSearchMatch> Matches);
