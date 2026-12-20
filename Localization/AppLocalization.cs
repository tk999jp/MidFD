namespace MidFD.Localization;

public static class AppLocalization
{
    private static readonly object InitializationLock = new();
    private static ILocalizer? _current;
    private static IReadOnlyList<AvailableLanguageOption>? _availableLanguages;

    public static ILocalizer Current
    {
        get
        {
            EnsureInitialized();
            return Volatile.Read(ref _current)!;
        }
    }

    public static IReadOnlyList<AvailableLanguageOption> AvailableLanguages
    {
        get
        {
            EnsureInitialized();
            return Volatile.Read(ref _availableLanguages)!;
        }
    }

    public static void SetCurrent(ILocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        Interlocked.Exchange(ref _current, localizer);
        EnsureAvailableLanguagesInitialized();
    }

    public static void SetCurrent(LocalizationSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(setup.Localizer);
        Interlocked.Exchange(ref _current, setup.Localizer);
        Interlocked.Exchange(ref _availableLanguages, setup.AvailableLanguages);
    }

    private static void EnsureInitialized()
    {
        if (Volatile.Read(ref _current) is not null && Volatile.Read(ref _availableLanguages) is not null)
        {
            return;
        }

        lock (InitializationLock)
        {
            if (_current is not null && _availableLanguages is not null)
            {
                return;
            }

            LocalizationSetup setup = CreateDefaultSetup(
                Path.Combine(AppContext.BaseDirectory, "Lang"),
                System.Globalization.CultureInfo.CurrentUICulture);
            _current ??= setup.Localizer;
            _availableLanguages ??= setup.AvailableLanguages;
        }
    }

    internal static LocalizationSetup CreateDefaultSetup(
        string? langDirectory = null,
        System.Globalization.CultureInfo? osUiCulture = null,
        Action<string>? diagnosticLogger = null)
        => JsonLocalizationService.CreateSetup(
            "auto",
            langDirectory ?? Path.Combine(AppContext.BaseDirectory, "Lang"),
            osUiCulture ?? System.Globalization.CultureInfo.CurrentUICulture,
            diagnosticLogger);

    private static void EnsureAvailableLanguagesInitialized()
    {
        if (Volatile.Read(ref _availableLanguages) is not null)
        {
            return;
        }

        lock (InitializationLock)
        {
            _availableLanguages ??= JsonLocalizationService.DiscoverAvailableLanguages(
                Path.Combine(AppContext.BaseDirectory, "Lang"));
        }
    }
}
