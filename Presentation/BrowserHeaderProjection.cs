using MidFD.Helpers;

namespace MidFD.Presentation;

internal static class BrowserHeaderProjection
{
    internal static IReadOnlyCollection<string> LocalizationResourceKeys { get; } = Array.AsReadOnly(new[]
    {
        "header.mark",
        "header.markSize",
        "header.sort.prefix"
    });

    public static string BuildRightText(
        HeaderPresentationHelper.DisplayStrings display,
        bool hasMarks,
        Func<string, string>? localize = null)
    {
        string Text(string key, string fallback) => localize?.Invoke(key) ?? fallback;
        if (!hasMarks)
        {
            return display.SortFilter;
        }

        string markText = $"{Text("header.mark", "Mark")}: {display.MarkCount} {Text("header.markSize", "MarkSize")}: {display.MarkSizeText}";
        string sortPrefix = Text("header.sort.prefix", "S") + ":";
        int sortIndex = display.SortFilter.IndexOf(sortPrefix, StringComparison.Ordinal);
        if (sortIndex < 0)
        {
            return string.IsNullOrWhiteSpace(display.SortFilter)
                ? markText
                : $"{display.SortFilter} {markText}";
        }

        string filterText = display.SortFilter[..sortIndex].TrimEnd();
        string sortText = display.SortFilter[sortIndex..].TrimStart();
        return string.IsNullOrWhiteSpace(filterText)
            ? $"{markText} {sortText}"
            : $"{filterText} {markText} {sortText}";
    }
}
