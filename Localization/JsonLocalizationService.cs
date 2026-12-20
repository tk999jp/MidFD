using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace MidFD.Localization;

public sealed record LocalizationSetup(
    ILocalizer Localizer,
    IReadOnlyList<AvailableLanguageOption> AvailableLanguages);

public static class JsonLocalizationService
{
    private const int SupportedSchemaVersion = 1;
    private const string EnglishLanguage = "en-US";
    private const string EmbeddedEnglishResourceName = "MidFD.Localization.Lang.en-US.json";

    public static ILocalizer Create(
        string? requestedLanguage,
        string? langDirectory = null,
        CultureInfo? osUiCulture = null,
        Action<string>? diagnosticLogger = null,
        CultureInfo? formattingCulture = null)
    {
        return CreateSetup(requestedLanguage, langDirectory, osUiCulture, diagnosticLogger, formattingCulture).Localizer;
    }

    public static LocalizationSetup CreateSetup(
        string? requestedLanguage,
        string? langDirectory = null,
        CultureInfo? osUiCulture = null,
        Action<string>? diagnosticLogger = null,
        CultureInfo? formattingCulture = null)
    {
        IReadOnlyList<LoadedPack> packs = LoadExternalPacks(langDirectory, diagnosticLogger);
        LoadedPack? embeddedEnglish = LoadEmbeddedEnglish(diagnosticLogger);
        ILocalizer localizer = new JsonLocalizer(
            ResolveRequestedLanguage(requestedLanguage, osUiCulture ?? CultureInfo.CurrentUICulture, packs),
            packs,
            embeddedEnglish,
            formattingCulture ?? CultureInfo.CurrentCulture,
            diagnosticLogger);

        var languages = packs
            .Select(static pack => new AvailableLanguageOption(pack.Language, pack.DisplayName))
            .ToList();
        if (embeddedEnglish is not null && !languages.Any(option => string.Equals(
                option.Language,
                embeddedEnglish.Language,
                StringComparison.OrdinalIgnoreCase)))
        {
            languages.Add(new AvailableLanguageOption(embeddedEnglish.Language, embeddedEnglish.DisplayName));
        }

        languages = languages
            .OrderBy(static option => option.Language, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static option => option.Language, StringComparer.Ordinal)
            .ToList();
        return new LocalizationSetup(localizer, languages);
    }

    public static IReadOnlyList<AvailableLanguageOption> DiscoverAvailableLanguages(
        string? langDirectory,
        Action<string>? diagnosticLogger = null)
    {
        IReadOnlyList<LoadedPack> packs = LoadExternalPacks(langDirectory, diagnosticLogger);
        var languages = packs
            .Select(static pack => new AvailableLanguageOption(pack.Language, pack.DisplayName))
            .ToList();
        LoadedPack? embeddedEnglish = LoadEmbeddedEnglish(diagnosticLogger);
        if (embeddedEnglish is not null && !languages.Any(option => string.Equals(
                option.Language,
                embeddedEnglish.Language,
                StringComparison.OrdinalIgnoreCase)))
        {
            languages.Add(new AvailableLanguageOption(embeddedEnglish.Language, embeddedEnglish.DisplayName));
        }

        return languages
            .OrderBy(static option => option.Language, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static option => option.Language, StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<LoadedPack> LoadExternalPacks(string? langDirectory, Action<string>? diagnosticLogger)
    {
        string directory = string.IsNullOrWhiteSpace(langDirectory)
            ? Path.Combine(AppContext.BaseDirectory, "Lang")
            : langDirectory;

        string[] paths;
        try
        {
            if (!Directory.Exists(directory))
            {
                return Array.Empty<LoadedPack>();
            }

            paths = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static path => path, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception ex)
        {
            Report(diagnosticLogger, $"Localization pack discovery failed for '{directory}': {ex.GetType().Name}.");
            return Array.Empty<LoadedPack>();
        }

        var candidates = new List<LoadedPack>(paths.Length);
        foreach (string path in paths)
        {
            try
            {
                string json = File.ReadAllText(path);
                if (TryParsePack(json, path, diagnosticLogger, out LoadedPack? pack))
                {
                    candidates.Add(pack!);
                }
            }
            catch (Exception ex)
            {
                Report(diagnosticLogger, $"Localization pack read failed for '{path}': {ex.GetType().Name}.");
            }
        }

        IGrouping<string, LoadedPack>[] groups = candidates
            .GroupBy(static pack => pack.Language, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (IGrouping<string, LoadedPack> group in groups.Where(static group => group.Count() > 1))
        {
            Report(diagnosticLogger, $"Multiple localization packs were found for '{group.Key}'; one was selected deterministically.");
        }

        return groups
            .Select(static group => group
                .OrderByDescending(static pack => string.Equals(
                    Path.GetFileName(pack.Path),
                    pack.Language + ".json",
                    StringComparison.OrdinalIgnoreCase))
                .ThenBy(static pack => pack.Path, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static pack => pack.Path, StringComparer.Ordinal)
                .First())
            .OrderBy(static pack => pack.Language, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static pack => pack.Language, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool TryParsePack(
        string json,
        string path,
        Action<string>? diagnosticLogger,
        out LoadedPack? pack)
    {
        pack = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("schemaVersion", out JsonElement schemaVersion) ||
                !schemaVersion.TryGetInt32(out int version) ||
                version != SupportedSchemaVersion ||
                !TryGetRequiredString(root, "language", out string language) ||
                !TryGetRequiredString(root, "displayName", out string displayName) ||
                !root.TryGetProperty("strings", out JsonElement stringsElement) ||
                stringsElement.ValueKind != JsonValueKind.Object)
            {
                Report(diagnosticLogger, $"Localization pack schema was rejected for '{path}'.");
                return false;
            }

            CultureInfo culture;
            try
            {
                culture = CultureInfo.GetCultureInfo(language);
            }
            catch (CultureNotFoundException)
            {
                Report(diagnosticLogger, $"Localization pack language was rejected for '{path}'.");
                return false;
            }

            var strings = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonProperty property in stringsElement.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    string? value = property.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(property.Name) && !string.IsNullOrWhiteSpace(value))
                    {
                        strings[property.Name] = value;
                    }
                }
            }

            pack = new LoadedPack(culture.Name, displayName, strings, path, culture);
            return true;
        }
        catch (JsonException ex)
        {
            Report(diagnosticLogger, $"Localization pack JSON was rejected for '{path}': {ex.GetType().Name}.");
            return false;
        }
    }

    private static LoadedPack? LoadEmbeddedEnglish(Action<string>? diagnosticLogger)
    {
        try
        {
            Assembly assembly = typeof(JsonLocalizationService).Assembly;
            using Stream? stream = assembly.GetManifestResourceStream(EmbeddedEnglishResourceName);
            if (stream is null)
            {
                Report(diagnosticLogger, "Embedded English localization pack is missing.");
                return null;
            }

            using var reader = new StreamReader(stream);
            string json = reader.ReadToEnd();
            return TryParsePack(json, EmbeddedEnglishResourceName, diagnosticLogger, out LoadedPack? pack)
                ? pack
                : null;
        }
        catch (Exception ex)
        {
            Report(diagnosticLogger, $"Embedded English localization pack could not be loaded: {ex.GetType().Name}.");
            return null;
        }
    }

    private static string ResolveRequestedLanguage(
        string? requestedLanguage,
        CultureInfo osUiCulture,
        IReadOnlyList<LoadedPack> packs)
    {
        if (!string.IsNullOrWhiteSpace(requestedLanguage) &&
            !string.Equals(requestedLanguage.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
        {
            string explicitLanguage = requestedLanguage.Trim();
            return packs.FirstOrDefault(pack => string.Equals(pack.Language, explicitLanguage, StringComparison.OrdinalIgnoreCase))?.Language
                ?? EnglishLanguage;
        }

        string osName = osUiCulture.Name;
        LoadedPack? exact = packs.FirstOrDefault(pack => string.Equals(pack.Language, osName, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact.Language;
        }

        string parentName = osUiCulture.Parent.Name;
        if (!string.IsNullOrWhiteSpace(parentName))
        {
            LoadedPack? parent = packs.FirstOrDefault(pack => string.Equals(pack.Language, parentName, StringComparison.OrdinalIgnoreCase));
            if (parent is not null)
            {
                return parent.Language;
            }
        }

        LoadedPack? sameIso = packs
            .Where(pack => string.Equals(pack.Culture.TwoLetterISOLanguageName, osUiCulture.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static pack => pack.Language, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static pack => pack.Language, StringComparer.Ordinal)
            .FirstOrDefault();
        return sameIso?.Language ?? EnglishLanguage;
    }

    private static bool TryGetRequiredString(JsonElement element, string propertyName, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(propertyName, out JsonElement property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? candidate = property.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        value = candidate;
        return true;
    }

    private static void Report(Action<string>? diagnosticLogger, string message)
    {
        if (diagnosticLogger is null)
        {
            return;
        }

        try
        {
            diagnosticLogger(message);
        }
        catch
        {
            // Localization diagnostics must never break startup or a user operation.
        }
    }

    private sealed record LoadedPack(
        string Language,
        string DisplayName,
        IReadOnlyDictionary<string, string> Strings,
        string Path,
        CultureInfo Culture);

    private sealed class JsonLocalizer : ILocalizer
    {
        private readonly IReadOnlyList<IReadOnlyDictionary<string, string>> _fallbacks;
        private readonly Action<string>? _diagnosticLogger;
        private readonly ConcurrentDictionary<string, byte> _reported = new(StringComparer.Ordinal);

        public JsonLocalizer(
            string language,
            IReadOnlyList<LoadedPack> packs,
            LoadedPack? embeddedEnglish,
            CultureInfo formattingCulture,
            Action<string>? diagnosticLogger)
        {
            LoadedPack? selected = packs.FirstOrDefault(pack => string.Equals(pack.Language, language, StringComparison.OrdinalIgnoreCase));
            LoadedPack? externalEnglish = packs.FirstOrDefault(pack => string.Equals(pack.Language, EnglishLanguage, StringComparison.OrdinalIgnoreCase));
            Language = selected?.Language ?? EnglishLanguage;
            FormattingCulture = formattingCulture;

            var fallbackList = new List<IReadOnlyDictionary<string, string>>(3);
            AddUnique(fallbackList, selected?.Strings);
            AddUnique(fallbackList, externalEnglish?.Strings);
            AddUnique(fallbackList, embeddedEnglish?.Strings);
            _fallbacks = fallbackList;
            _diagnosticLogger = diagnosticLogger;
        }

        public string Language { get; }

        public CultureInfo FormattingCulture { get; }

        public string Get(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return key ?? string.Empty;
            }

            foreach (IReadOnlyDictionary<string, string> strings in _fallbacks)
            {
                if (strings.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            ReportOnce($"missing:{key}", $"Localization key '{key}' was not found.");
            return key;
        }

        public string Format(string key, params object?[] arguments)
        {
            if (string.IsNullOrEmpty(key))
            {
                return key ?? string.Empty;
            }

            foreach (IReadOnlyDictionary<string, string> strings in _fallbacks)
            {
                if (!strings.TryGetValue(key, out string? format) || string.IsNullOrWhiteSpace(format))
                {
                    continue;
                }

                try
                {
                    return string.Format(FormattingCulture, format, arguments ?? Array.Empty<object?>());
                }
                catch (FormatException)
                {
                    ReportOnce($"format:{key}", $"Localization format for key '{key}' was rejected.");
                }
            }

            ReportOnce($"missing:{key}", $"Localization key '{key}' was not found.");
            return key;
        }

        private void ReportOnce(string identity, string message)
        {
            if (_reported.TryAdd(identity, 0))
            {
                Report(_diagnosticLogger, message);
            }
        }

        private static void AddUnique(
            List<IReadOnlyDictionary<string, string>> target,
            IReadOnlyDictionary<string, string>? strings)
        {
            if (strings is null || target.Any(existing => ReferenceEquals(existing, strings)))
            {
                return;
            }

            target.Add(strings);
        }
    }
}
