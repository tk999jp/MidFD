using System.Globalization;

namespace MidFD.Localization;

public sealed record AvailableLanguageOption(string Language, string DisplayName);

public interface ILocalizer
{
    string Language { get; }

    CultureInfo FormattingCulture { get; }

    string Get(string key);

    string Format(string key, params object?[] arguments);
}
