using MidFD.Commands;

namespace MidFD.Services;

internal static class CommandLocalization
{
    public static string ResolveDisplayName(CommandDefinition definition)
        => Resolve(definition.DisplayNameResourceKey, definition.DisplayName);

    public static string ResolveDescription(CommandDefinition definition)
        => Resolve(definition.DescriptionResourceKey, definition.Description);

    public static string ResolveCategory(CommandDefinition definition)
        => Resolve(definition.CategoryResourceKey, definition.Category);

    public static bool TryResolveDisplayName(CommandDefinition definition, out string value)
        => TryResolve(definition.DisplayNameResourceKey, out value);

    public static bool TryResolveDescription(CommandDefinition definition, out string value)
        => TryResolve(definition.DescriptionResourceKey, out value);

    public static string ResolveSearchTerms(CommandDefinition definition)
    {
        return string.Join(
            " ",
            definition.DisplayName,
            definition.Description,
            ResolveDisplayName(definition),
            ResolveDescription(definition),
            definition.Id,
            definition.Category,
            ResolveCategory(definition));
    }

    private static string Resolve(string key, string fallback)
    {
        return TryResolve(key, out string value) ? value : fallback;
    }

    private static bool TryResolve(string key, out string value)
    {
        value = UiText.Get(key);
        return !string.Equals(value, key, StringComparison.Ordinal);
    }
}
