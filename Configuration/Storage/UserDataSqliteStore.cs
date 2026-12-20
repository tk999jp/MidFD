using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MidFD.Services;

namespace MidFD.Configuration.Storage;

internal static class UserDataSqliteStore
{
    private const string EntriesTable = "user_data_entries";
    private const string ConflictsTable = "user_data_migration_conflicts";

    internal static string GetSharedDatabasePath(string appBaseDirectory)
        => Path.Combine(Path.GetFullPath(appBaseDirectory), "Data", "Settings", "user_data.db");

    internal static string GetProfileDatabasePath(string settingsDatabasePath)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsDatabasePath)) ?? AppContext.BaseDirectory,
            "user_data.db");

    internal static bool TryEnsureCreated(string databasePath, out string? error)
    {
        try
        {
            using SqliteConnection connection = Open(databasePath);
            EnsureSchema(connection);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            LogService.Warn($"Could not initialize user data database '{databasePath}': {ex.Message}");
            return false;
        }
    }

    internal static bool TryLoad<T>(string databasePath, string dataId, Func<string, T?> deserialize,
        out bool found, out T? value, out LegacySourceIdentity? sourceIdentity, out string? error)
    {
        found = false;
        value = default;
        sourceIdentity = null;
        try
        {
            using SqliteConnection connection = Open(databasePath);
            EnsureSchema(connection);
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = $"SELECT payload_json, legacy_source_path, legacy_source_sha256, legacy_imported_utc FROM {EntriesTable} WHERE data_id = $dataId;";
            command.Parameters.AddWithValue("$dataId", dataId);
            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read())
            {
                error = null;
                return true;
            }

            value = deserialize(reader.GetString(0))
                ?? throw new InvalidDataException($"User data row '{dataId}' contains an empty payload.");
            found = true;
            if (!reader.IsDBNull(1) && !reader.IsDBNull(2))
            {
                sourceIdentity = new LegacySourceIdentity(
                    reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3));
            }
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            found = false;
            value = default;
            sourceIdentity = null;
            error = ex.Message;
            return false;
        }
    }

    internal static bool TryHasEntry(string databasePath, string dataId, out bool exists, out string? error)
    {
        exists = false;
        try
        {
            using SqliteConnection connection = Open(databasePath);
            EnsureSchema(connection);
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = $"SELECT 1 FROM {EntriesTable} WHERE data_id = $dataId LIMIT 1;";
            command.Parameters.AddWithValue("$dataId", dataId);
            exists = command.ExecuteScalar() is not null;
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    internal static bool TrySave<T>(string databasePath, string dataId, T value,
        JsonSerializerOptions serializerOptions, out string? error)
    {
        string payload;
        try
        {
            payload = JsonSerializer.Serialize(value, serializerOptions);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            LogService.Error($"Failed to serialize user data '{dataId}' for '{databasePath}'.", ex);
            return false;
        }

        return TrySavePayload(databasePath, dataId, payload, out error);
    }

    internal static bool TrySavePayload(string databasePath, string dataId, string payload, out string? error)
    {
        try
        {
            using SqliteConnection connection = Open(databasePath);
            EnsureSchema(connection);
            using SqliteTransaction transaction = connection.BeginTransaction();
            using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"""
                INSERT INTO {EntriesTable} (data_id, payload_json, updated_utc)
                VALUES ($dataId, $payload, $updatedUtc)
                ON CONFLICT(data_id) DO UPDATE SET
                    payload_json = excluded.payload_json,
                    updated_utc = excluded.updated_utc;
                """;
            command.Parameters.AddWithValue("$dataId", dataId);
            command.Parameters.AddWithValue("$payload", payload);
            command.Parameters.AddWithValue("$updatedUtc", DateTime.UtcNow.ToString("O"));
            command.ExecuteNonQuery();
            transaction.Commit();
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            LogService.Error($"Failed to save user data '{dataId}' to '{databasePath}'.", ex);
            return false;
        }
    }

    internal static LegacyImportResult ImportLegacy<T>(string databasePath, string dataId, string legacyPath,
        JsonSerializerOptions serializerOptions, Func<byte[], T?> deserializeLegacy, Func<string, T?> deserializeStored,
        Func<T, string>? serializeNormalizedPayload = null)
    {
        string fullLegacyPath;
        try { fullLegacyPath = Path.GetFullPath(legacyPath); }
        catch (Exception ex) { return Failure(ex.Message); }

        if (!TryReadRawRow(databasePath, dataId, out RawRow? existingRow, out string? readError))
            return Failure(readError ?? "SQLite row could not be read.");

        if (existingRow is not null)
        {
            try
            {
                _ = deserializeStored(existingRow.Payload)
                    ?? throw new InvalidDataException($"User data row '{dataId}' contains an empty payload.");
            }
            catch (Exception ex)
            {
                return Failure($"Database payload is invalid: {ex.Message}");
            }

            if (!TryReadLegacyBytes(fullLegacyPath, out byte[]? currentBytes, out string? sourceError, out bool sourceMissing))
            {
                if (sourceMissing)
                    return new LegacyImportResult(LegacyImportState.DatabaseAlreadyPresent, false, false, null);

                RecordConflict(databasePath, dataId, fullLegacyPath, "unreadable", sourceError ?? "Legacy source could not be read.");
                return new LegacyImportResult(LegacyImportState.Conflict, false, false, sourceError);
            }

            string currentHash = ComputeSha256(currentBytes!);
            if (existingRow.LegacySourcePath is not null && existingRow.LegacySourceHash is not null
                && PathsEqual(existingRow.LegacySourcePath, fullLegacyPath)
                && string.Equals(existingRow.LegacySourceHash, currentHash, StringComparison.OrdinalIgnoreCase))
            {
                bool archived = TryArchiveLegacySource(databasePath, dataId, fullLegacyPath, currentHash, out string? archiveError);
                return new LegacyImportResult(LegacyImportState.DatabaseAlreadyPresent, false, archived, archiveError);
            }

            RecordConflict(databasePath, dataId, fullLegacyPath, currentHash,
                "A database row already exists and the legacy JSON does not match its recorded import source.");
            return new LegacyImportResult(LegacyImportState.Conflict, false, false, null);
        }

        if (!TryReadLegacyBytes(fullLegacyPath, out byte[]? bytes, out string? error, out bool legacyMissing))
            return legacyMissing
                ? new LegacyImportResult(LegacyImportState.LegacyMissing, false, false, null)
                : Failure(error ?? "Legacy source could not be read.");

        T payloadValue;
        try
        {
            payloadValue = deserializeLegacy(bytes!)
                ?? throw new InvalidDataException("Legacy JSON payload is empty.");
        }
        catch (Exception ex)
        {
            LogService.Warn($"Legacy JSON import for '{dataId}' was rejected and preserved at '{fullLegacyPath}': {ex.Message}");
            return Failure(ex.Message);
        }

        string sourceHash = ComputeSha256(bytes!);
        string payload;
        try { payload = serializeNormalizedPayload is null
            ? JsonSerializer.Serialize(payloadValue, serializerOptions)
            : serializeNormalizedPayload(payloadValue); }
        catch (Exception ex) { return Failure($"Normalized legacy payload could not be serialized: {ex.Message}"); }

        bool inserted;
        RawRow? racedRow = null;
        try
        {
            using SqliteConnection connection = Open(databasePath);
            EnsureSchema(connection);
            using SqliteTransaction transaction = connection.BeginTransaction();
            using SqliteCommand insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = $"""
                INSERT OR IGNORE INTO {EntriesTable}
                    (data_id, payload_json, updated_utc, legacy_source_path, legacy_source_sha256, legacy_imported_utc)
                VALUES ($dataId, $payload, $updatedUtc, $legacyPath, $legacyHash, $importedUtc);
                """;
            insert.Parameters.AddWithValue("$dataId", dataId);
            insert.Parameters.AddWithValue("$payload", payload);
            string now = DateTime.UtcNow.ToString("O");
            insert.Parameters.AddWithValue("$updatedUtc", now);
            insert.Parameters.AddWithValue("$legacyPath", fullLegacyPath);
            insert.Parameters.AddWithValue("$legacyHash", sourceHash);
            insert.Parameters.AddWithValue("$importedUtc", now);
            inserted = insert.ExecuteNonQuery() == 1;
            if (!inserted) racedRow = ReadRawRow(connection, transaction, dataId);
            transaction.Commit();
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to import legacy JSON '{fullLegacyPath}' into '{databasePath}'.", ex);
            return Failure(ex.Message);
        }

        if (!inserted)
        {
            if (racedRow is null) return Failure("A concurrent import created a row that could not be read.");
            try
            {
                _ = deserializeStored(racedRow.Payload)
                    ?? throw new InvalidDataException($"User data row '{dataId}' contains an empty payload.");
            }
            catch (Exception ex) { return Failure($"Concurrent database payload is invalid: {ex.Message}"); }

            if (racedRow.LegacySourcePath is not null && racedRow.LegacySourceHash is not null
                && PathsEqual(racedRow.LegacySourcePath, fullLegacyPath)
                && string.Equals(racedRow.LegacySourceHash, sourceHash, StringComparison.OrdinalIgnoreCase))
            {
                bool archived = TryArchiveLegacySource(databasePath, dataId, fullLegacyPath, sourceHash, out string? archiveError);
                return new LegacyImportResult(LegacyImportState.DatabaseAlreadyPresent, false, archived, archiveError);
            }
            RecordConflict(databasePath, dataId, fullLegacyPath, sourceHash,
                "A database row was created while importing a different legacy source.");
            return new LegacyImportResult(LegacyImportState.Conflict, false, false, null);
        }

        bool sourceArchived = TryArchiveLegacySource(databasePath, dataId, fullLegacyPath, sourceHash, out string? archiveFailure);
        return new LegacyImportResult(LegacyImportState.Imported, true, sourceArchived, archiveFailure);
    }

    internal static bool TryReadLegacyBytes(string path, out byte[]? bytes, out string? error, out bool missing)
    {
        bytes = null;
        missing = false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > JsonResourceSafety.MaxJsonBytes)
                throw new InvalidDataException($"Legacy JSON exceeds {JsonResourceSafety.MaxJsonBytes} bytes.");
            byte[] buffer = new byte[checked((int)stream.Length)];
            stream.ReadExactly(buffer);
            bytes = buffer;
            error = null;
            return true;
        }
        catch (FileNotFoundException)
        {
            missing = true;
            error = null;
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            missing = true;
            error = null;
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool TryReadRawRow(string databasePath, string dataId, out RawRow? row, out string? error)
    {
        row = null;
        try
        {
            using SqliteConnection connection = Open(databasePath);
            EnsureSchema(connection);
            row = ReadRawRow(connection, null, dataId);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static RawRow? ReadRawRow(SqliteConnection connection, SqliteTransaction? transaction, string dataId)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT payload_json, legacy_source_path, legacy_source_sha256, legacy_imported_utc FROM {EntriesTable} WHERE data_id = $dataId;";
        command.Parameters.AddWithValue("$dataId", dataId);
        using SqliteDataReader reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return new RawRow(reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3));
    }

    private static bool TryArchiveLegacySource(string databasePath, string dataId, string sourcePath,
        string importedHash, out string? error)
    {
        error = null;
        if (!TryReadLegacyBytes(sourcePath, out byte[]? currentBytes, out error, out bool sourceMissing))
        {
            if (sourceMissing) return true;
            RecordConflict(databasePath, dataId, sourcePath, "unreadable", error ?? "Legacy source could not be read before backup.");
            LogService.Warn($"Imported legacy JSON remains in place because it could not be archived: '{sourcePath}'. {error}");
            return false;
        }

        string currentHash = ComputeSha256(currentBytes!);
        if (!string.Equals(currentHash, importedHash, StringComparison.OrdinalIgnoreCase))
        {
            error = "Legacy JSON changed after import; it was kept and recorded as a conflict.";
            RecordConflict(databasePath, dataId, sourcePath, currentHash, error);
            LogService.Warn($"{error} Source='{sourcePath}'.");
            return false;
        }

        for (int index = 0; index < 10000; index++)
        {
            string backupPath = index == 0 ? sourcePath + ".bak" : sourcePath + $".bak.{index}";
            if (File.Exists(backupPath)) continue;
            try
            {
                File.Move(sourcePath, backupPath, overwrite: false);
                return true;
            }
            catch (IOException ex) when (File.Exists(backupPath))
            {
                error = ex.Message;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                LogService.Warn($"User data was imported, but legacy backup failed. Source='{sourcePath}' Error={ex.Message}");
                return false;
            }
        }

        error ??= "No unused sequential backup name was available.";
        LogService.Warn($"User data was imported, but legacy backup failed. Source='{sourcePath}' Error={error}");
        return false;
    }

    private static void RecordConflict(string databasePath, string dataId, string sourcePath, string sourceHash, string reason)
    {
        try
        {
            using SqliteConnection connection = Open(databasePath);
            EnsureSchema(connection);
            using SqliteTransaction transaction = connection.BeginTransaction();
            using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"""
                INSERT INTO {ConflictsTable} (data_id, legacy_source_path, observed_sha256, detected_utc, reason)
                VALUES ($dataId, $path, $hash, $detectedUtc, $reason)
                ON CONFLICT(data_id, legacy_source_path, observed_sha256) DO UPDATE SET
                    detected_utc = excluded.detected_utc,
                    reason = excluded.reason;
                """;
            command.Parameters.AddWithValue("$dataId", dataId);
            command.Parameters.AddWithValue("$path", sourcePath);
            command.Parameters.AddWithValue("$hash", sourceHash);
            command.Parameters.AddWithValue("$detectedUtc", DateTime.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$reason", reason);
            command.ExecuteNonQuery();
            transaction.Commit();
        }
        catch (Exception ex)
        {
            LogService.Warn($"Could not persist legacy JSON conflict for '{dataId}' at '{sourcePath}': {ex.Message}");
        }
    }

    private static SqliteConnection Open(string databasePath)
    {
        string fullPath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath) ?? AppContext.BaseDirectory);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    private static void EnsureSchema(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {EntriesTable} (
                data_id TEXT NOT NULL PRIMARY KEY,
                payload_json TEXT NOT NULL,
                updated_utc TEXT NOT NULL,
                legacy_source_path TEXT NULL,
                legacy_source_sha256 TEXT NULL,
                legacy_imported_utc TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS {ConflictsTable} (
                data_id TEXT NOT NULL,
                legacy_source_path TEXT NOT NULL,
                observed_sha256 TEXT NOT NULL,
                detected_utc TEXT NOT NULL,
                reason TEXT NOT NULL,
                PRIMARY KEY (data_id, legacy_source_path, observed_sha256)
            );
            """;
        command.ExecuteNonQuery();
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private static string ComputeSha256(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes));

    private static LegacyImportResult Failure(string? error)
        => new(LegacyImportState.Failed, false, false, error);

    private sealed record RawRow(string Payload, string? LegacySourcePath, string? LegacySourceHash, string? LegacyImportedUtc);

    internal sealed record LegacySourceIdentity(string Path, string Hash, string? ImportedUtc);
    internal enum LegacyImportState { LegacyMissing, Imported, DatabaseAlreadyPresent, Conflict, Failed }
    internal sealed record LegacyImportResult(LegacyImportState State, bool Imported, bool SourceArchived, string? Error);
}
