using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;

namespace MidFD.Helpers
{
    public static class FontResolver
    {
        public const string SystemDefaultFontFamily = "@MidFD:SystemDefaultFontFamily";

        private static readonly string[] JapaneseMonospaceCandidates =
        [
            "BIZ UDゴシック",
            "BIZ UDGothic",
            "ＭＳ ゴシック",
            "MS Gothic",
            "Consolas",
            "Cascadia Mono",
            "Lucida Console"
        ];

        private static readonly string[] SimplifiedChineseMonospaceCandidates =
        [
            "NSimSun",
            "新宋体",
            "SimSun",
            "Consolas",
            "Cascadia Mono",
            "Lucida Console"
        ];

        private static readonly string[] TraditionalChineseMonospaceCandidates =
        [
            "MingLiU",
            "PMingLiU",
            "細明體",
            "Consolas",
            "Cascadia Mono",
            "Lucida Console"
        ];

        private static readonly string[] KoreanMonospaceCandidates =
        [
            "D2Coding",
            "Consolas",
            "Cascadia Mono",
            "Lucida Console"
        ];

        private static readonly string[] WesternMonospaceCandidates =
        [
            "Consolas",
            "Cascadia Mono",
            "Lucida Console",
            "Courier New"
        ];

        private static readonly ConcurrentDictionary<string, string> ResolvedMonospaceFonts = new(StringComparer.OrdinalIgnoreCase);

        public static bool IsSystemDefaultFontFamily(string? familyName)
            => string.Equals(familyName?.Trim(), SystemDefaultFontFamily, StringComparison.OrdinalIgnoreCase);

        public static string ResolveSystemUiFontFamily()
        {
            try
            {
                return SystemFonts.MessageBoxFont.FontFamily.Name;
            }
            catch
            {
                try
                {
                    return SystemFonts.DefaultFont.FontFamily.Name;
                }
                catch
                {
                    return FontFamily.GenericSansSerif.Name;
                }
            }
        }

        public static string ResolveMonospaceFontFamily()
            => ResolveMonospaceFontFamily(CultureInfo.CurrentUICulture);

        internal static string ResolveMonospaceFontFamily(CultureInfo systemUiCulture)
        {
            ArgumentNullException.ThrowIfNull(systemUiCulture);
            string cacheKey = systemUiCulture.Name;
            if (ResolvedMonospaceFonts.TryGetValue(cacheKey, out string? cached))
                return cached;

            IReadOnlyList<string> candidates = GetMonospaceCandidates(systemUiCulture);
            try
            {
                using var collection = new InstalledFontCollection();
                var installedNames = new HashSet<string>(
                    collection.Families.Select(family => family.Name),
                    StringComparer.OrdinalIgnoreCase);

                foreach (string candidate in candidates)
                {
                    if (installedNames.Contains(candidate))
                    {
                        ResolvedMonospaceFonts.TryAdd(cacheKey, candidate);
                        return candidate;
                    }
                }
            }
            catch
            {
                // Fall back to GDI+'s generic monospace mapping if font enumeration fails.
            }

            string fallback;
            try
            {
                using var family = FontFamily.GenericMonospace;
                fallback = family.Name;
            }
            catch
            {
                fallback = "Consolas";
            }

            ResolvedMonospaceFonts.TryAdd(cacheKey, fallback);
            return ResolvedMonospaceFonts[cacheKey];
        }

        internal static IReadOnlyList<string> GetMonospaceCandidates(CultureInfo systemUiCulture)
        {
            string name = systemUiCulture.Name;
            if (systemUiCulture.TwoLetterISOLanguageName.Equals("ja", StringComparison.OrdinalIgnoreCase))
                return JapaneseMonospaceCandidates;

            if (systemUiCulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase))
            {
                bool traditional = name.Contains("Hant", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("zh-TW", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("zh-HK", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("zh-MO", StringComparison.OrdinalIgnoreCase);
                return traditional ? TraditionalChineseMonospaceCandidates : SimplifiedChineseMonospaceCandidates;
            }

            if (systemUiCulture.TwoLetterISOLanguageName.Equals("ko", StringComparison.OrdinalIgnoreCase))
                return KoreanMonospaceCandidates;

            return WesternMonospaceCandidates;
        }

        private static readonly int[] LocalizedNameProbeLcids =
        [
            1033, // en-US
            1041, // ja-JP
            2052, // zh-CN
            1028, // zh-TW
            1042, // ko-KR
            0     // neutral / system fallback
        ];

        public static bool IsFontInstalled(string? familyName, out string normalizedName)
        {
            normalizedName = string.Empty;
            if (string.IsNullOrWhiteSpace(familyName) || IsSystemDefaultFontFamily(familyName))
            {
                return false;
            }

            string trimmed = familyName.Trim();
            try
            {
                using (var collection = new InstalledFontCollection())
                {
                    foreach (var family in collection.Families)
                    {
                        if (string.Equals(family.Name, trimmed, StringComparison.OrdinalIgnoreCase))
                        {
                            normalizedName = family.Name;
                            return true;
                        }
                    }

                    int currentLcid = CultureInfo.CurrentUICulture.LCID;
                    foreach (var family in collection.Families)
                    {
                        if (MatchesLocalizedFamilyName(family, trimmed, currentLcid))
                        {
                            normalizedName = family.Name;
                            return true;
                        }
                    }
                }
            }
            catch
            {
                // Fallback or ignore
            }
            return false;
        }

        private static bool MatchesLocalizedFamilyName(FontFamily family, string targetName, int currentLcid)
        {
            try
            {
                if (string.Equals(family.GetName(currentLcid), targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch
            {
                // Ignore unsupported culture query for this font family.
            }

            foreach (int lcid in LocalizedNameProbeLcids)
            {
                if (lcid == currentLcid)
                {
                    continue;
                }

                try
                {
                    if (string.Equals(family.GetName(lcid), targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch
                {
                    // Ignore unsupported culture query for this font family.
                }
            }

            return false;
        }

        public static Font CreateSystemUiFont(float size, FontStyle style = FontStyle.Regular)
        {
            try
            {
                return new Font(SystemFonts.MessageBoxFont.FontFamily, size, style, GraphicsUnit.Point);
            }
            catch
            {
                try
                {
                    return new Font(SystemFonts.DefaultFont.FontFamily, size, style, GraphicsUnit.Point);
                }
                catch
                {
                    return new Font(FontFamily.GenericSansSerif, size, style, GraphicsUnit.Point);
                }
            }
        }

        public static Font CreateMonospaceFont(float size, FontStyle style = FontStyle.Regular)
        {
            string familyName = ResolveMonospaceFontFamily();
            try
            {
                return new Font(familyName, size, style, GraphicsUnit.Point);
            }
            catch
            {
                return new Font(FontFamily.GenericMonospace, size, style, GraphicsUnit.Point);
            }
        }

        public static Font CreateFileListFont(string familyName, float size, FontStyle style = FontStyle.Regular)
            => IsSystemDefaultFontFamily(familyName)
                ? CreateMonospaceFont(size, style)
                : CreateFont(familyName, size, style);

        public static Font CreateViewerFont(string familyName, float size, FontStyle style = FontStyle.Regular)
            => IsSystemDefaultFontFamily(familyName)
                ? CreateMonospaceFont(size, style)
                : CreateFont(familyName, size, style);

        public static Font CreateFont(string familyName, float size, FontStyle style = FontStyle.Regular)
        {
            if (IsSystemDefaultFontFamily(familyName))
            {
                return CreateSystemUiFont(size, style);
            }

            if (IsFontInstalled(familyName, out string normalizedName))
            {
                try
                {
                    return new Font(normalizedName, size, style);
                }
                catch
                {
                    // Fallback
                }
            }

            string fallbackName = ResolveMonospaceFontFamily();
            try
            {
                return new Font(fallbackName, size, style);
            }
            catch
            {
                return new Font(FontFamily.GenericMonospace, size, style);
            }
        }
    }
}
