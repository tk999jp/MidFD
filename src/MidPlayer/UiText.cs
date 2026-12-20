using MidFD.Localization;

namespace MidFD.Services;

internal static class UiText
{
    public static string Get(string key) => AppLocalization.Current.Get(key);

    public static string Format(string key, params object?[] arguments)
        => AppLocalization.Current.Format(key, arguments);
}
