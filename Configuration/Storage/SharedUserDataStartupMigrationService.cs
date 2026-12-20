using MidFD.Services;

namespace MidFD.Configuration.Storage;

internal static class SharedUserDataStartupMigrationService
{
    internal const string QuickAccessDataId = QuickAccessStorage.UserDataId;
    internal const string MarkSlotsDataId = MarkSlotStorage.UserDataId;
    internal const string ExternalToolsDataId = ExternalToolCommandStorage.UserDataId;
    internal const string CommandPaletteUsageDataId = CommandPaletteUsageStorage.UserDataId;

    internal static string GetDatabasePath(string appBaseDirectory)
        => UserDataSqliteStore.GetSharedDatabasePath(appBaseDirectory);

    internal static void InitializeForCurrentApplication(int markSlotCount)
        => Initialize(GetDatabasePath(AppContext.BaseDirectory),
            QuickAccessStorage.GetLegacyFilePath(),
            MarkSlotStorage.GetLegacyFilePath(),
            ExternalToolCommandStorage.GetLegacyFilePath(),
            CommandPaletteUsageStorage.GetLegacyFilePath(),
            markSlotCount);

    internal static void Initialize(string databasePath, string quickAccessPath, string markSlotsPath,
        string externalToolsPath, string commandPaletteUsagePath, int markSlotCount)
    {
        if (!UserDataSqliteStore.TryEnsureCreated(databasePath, out string? schemaError))
        {
            LogService.Warn($"Shared user data migration could not initialize '{databasePath}': {schemaError}");
            return;
        }

        LogImport(QuickAccessStorage.ImportLegacyToDatabase(databasePath, quickAccessPath), QuickAccessDataId);
        LogImport(MarkSlotStorage.ImportLegacyToDatabase(databasePath, markSlotsPath, markSlotCount), MarkSlotsDataId);
        LogImport(ExternalToolCommandStorage.ImportLegacyToDatabase(databasePath, externalToolsPath), ExternalToolsDataId);
        LogImport(CommandPaletteUsageStorage.ImportLegacyToDatabase(databasePath, commandPaletteUsagePath), CommandPaletteUsageDataId);
    }

    private static void LogImport(UserDataSqliteStore.LegacyImportResult result, string dataId)
    {
        if (result.State == UserDataSqliteStore.LegacyImportState.Failed)
            LogService.Warn($"Startup migration for '{dataId}' did not complete. Legacy source was preserved. {result.Error}");
        else if (result.State == UserDataSqliteStore.LegacyImportState.Conflict)
            LogService.Warn($"Startup migration for '{dataId}' found an unimported legacy conflict. The SQLite value remains authoritative.");
        else if (!result.SourceArchived && result.Imported)
            LogService.Warn($"Startup migration for '{dataId}' succeeded, but its legacy source remains for backup retry. {result.Error}");
    }
}
