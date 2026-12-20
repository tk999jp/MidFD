extern alias MidPlayerLite;

using System.Globalization;
using LiteLocalization = MidPlayerLite::MidFD.Localization;

namespace MidFD.Services;

internal sealed record UiLanguageOption(string Language, string DisplayName);

internal static class UiText
{
    private static string DefaultLangDirectory => Path.Combine(AppContext.BaseDirectory, "Lang");

    public static string EffectiveLanguage => LiteLocalization.AppLocalization.Current.Language;

    public static CultureInfo FormattingCulture => LiteLocalization.AppLocalization.Current.FormattingCulture;

    public static string Get(string key) => LiteLocalization.AppLocalization.Current.Get(key);

    public static string Format(string key, params object?[] arguments)
        => LiteLocalization.AppLocalization.Current.Format(key, arguments);

    public static void Initialize(
        string? requestedLanguage,
        string? langDirectory = null,
        CultureInfo? osUiCulture = null,
        Action<string>? diagnosticLogger = null)
    {
        LiteLocalization.AppLocalization.SetCurrent(
            LiteLocalization.JsonLocalizationService.CreateSetup(
                requestedLanguage,
                langDirectory ?? DefaultLangDirectory,
                osUiCulture ?? CultureInfo.CurrentUICulture,
                diagnosticLogger,
                CultureInfo.CurrentCulture));
    }

    public static IReadOnlyList<UiLanguageOption> DiscoverAvailableLanguages(
        string? langDirectory = null,
        Action<string>? diagnosticLogger = null)
        => (string.IsNullOrWhiteSpace(langDirectory) && diagnosticLogger is null
                ? LiteLocalization.AppLocalization.AvailableLanguages
                : LiteLocalization.JsonLocalizationService.DiscoverAvailableLanguages(
                    langDirectory ?? DefaultLangDirectory,
                    diagnosticLogger))
            .Select(static option => new UiLanguageOption(option.Language, option.DisplayName))
            .ToArray();

    internal static UiTextCatalog CreateCatalogForTest(
        string requestedLanguage,
        string? langDirectory = null,
        CultureInfo? osUiCulture = null,
        Action<string>? diagnosticLogger = null)
        => new(LiteLocalization.JsonLocalizationService.Create(
            requestedLanguage,
            langDirectory ?? DefaultLangDirectory,
            osUiCulture ?? CultureInfo.CurrentUICulture,
            diagnosticLogger,
            CultureInfo.CurrentCulture));

    internal static IDisposable UseForTest(
        string requestedLanguage,
        string? langDirectory = null,
        CultureInfo? osUiCulture = null,
        Action<string>? diagnosticLogger = null)
    {
        LiteLocalization.ILocalizer previous = LiteLocalization.AppLocalization.Current;
        IReadOnlyList<LiteLocalization.AvailableLanguageOption> previousLanguages = LiteLocalization.AppLocalization.AvailableLanguages;
        Initialize(requestedLanguage, langDirectory, osUiCulture, diagnosticLogger);
        return new RestoreScope(previous, previousLanguages);
    }

    private sealed class RestoreScope(
        LiteLocalization.ILocalizer previous,
        IReadOnlyList<LiteLocalization.AvailableLanguageOption> previousLanguages) : IDisposable
    {
        private LiteLocalization.ILocalizer? _previous = previous;

        public void Dispose()
        {
            LiteLocalization.ILocalizer? previous = Interlocked.Exchange(ref _previous, null);
            if (previous is not null)
            {
                LiteLocalization.AppLocalization.SetCurrent(
                    new LiteLocalization.LocalizationSetup(previous, previousLanguages));
            }
        }
    }
}

internal sealed class UiTextCatalog(LiteLocalization.ILocalizer localizer)
{
    public string EffectiveLanguage => localizer.Language;

    public CultureInfo FormattingCulture => localizer.FormattingCulture;

    public string Get(string key) => localizer.Get(key);

    public string Format(string key, params object?[] arguments) => localizer.Format(key, arguments);
}
