using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MidFD.Standalone;

internal static class StandalonePlayerSettingsSqliteStore
{
    internal const string DataId = "standalone_player_settings";
    private const string EntriesTable = "user_data_entries";
    private const string ConflictsTable = "user_data_migration_conflicts";
    private const int SqliteOk = 0;
    private const int SqliteRow = 100;
    private const int SqliteDone = 101;
    private const int OpenReadWrite = 0x00000002;
    private const int OpenCreate = 0x00000004;
    private static readonly IntPtr SqliteTransient = new(-1);

    internal static string GetDatabasePath(string legacyJsonPath)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(legacyJsonPath))!, "midplayer.settings.db");

    internal static bool TryRead(string databasePath, out string? payload, out bool found, out string? error)
    {
        payload = null;
        found = false;
        try
        {
            using NativeDatabase database = Open(databasePath);
            EnsureSchema(database.Handle);
            IntPtr statement = Prepare(database.Handle,
                $"SELECT payload_json FROM {EntriesTable} WHERE data_id = ?1;");
            try
            {
                BindText(database.Handle, statement, 1, DataId);
                int result = sqlite3_step(statement);
                if (result == SqliteDone)
                {
                    error = null;
                    return true;
                }
                if (result != SqliteRow) Check(database.Handle, result, "Reading MidPlayer settings");
                payload = ReadColumnText(statement, 0);
                found = true;
                error = null;
                return true;
            }
            finally { sqlite3_finalize(statement); }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    internal static bool TrySave(string databasePath, string payload, out string? error)
    {
        try
        {
            using NativeDatabase database = Open(databasePath);
            EnsureSchema(database.Handle);
            Execute(database.Handle, "BEGIN IMMEDIATE;");
            try
            {
                IntPtr statement = Prepare(database.Handle, $"""
                    INSERT INTO {EntriesTable} (data_id, payload_json, updated_utc)
                    VALUES (?1, ?2, ?3)
                    ON CONFLICT(data_id) DO UPDATE SET
                        payload_json = excluded.payload_json,
                        updated_utc = excluded.updated_utc;
                    """);
                try
                {
                    BindText(database.Handle, statement, 1, DataId);
                    BindText(database.Handle, statement, 2, payload);
                    BindText(database.Handle, statement, 3, DateTime.UtcNow.ToString("O"));
                    StepDone(database.Handle, statement, "Saving MidPlayer settings");
                }
                finally { sqlite3_finalize(statement); }
                Execute(database.Handle, "COMMIT;");
            }
            catch
            {
                try { Execute(database.Handle, "ROLLBACK;"); } catch { }
                throw;
            }
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    internal static LegacyImportResult ImportLegacy(string databasePath, string legacyPath,
        Func<byte[], string> normalizeLegacyPayload, Func<string, bool> validateStoredPayload)
    {
        string fullLegacyPath;
        try { fullLegacyPath = Path.GetFullPath(legacyPath); }
        catch (Exception ex) { return new(LegacyImportState.Failed, ex.Message); }

        if (!TryReadRow(databasePath, out StoredRow? existing, out string? readError))
            return new(LegacyImportState.Failed, readError);
        if (existing is not null)
        {
            if (!validateStoredPayload(existing.Payload))
                return new(LegacyImportState.Failed, "SQLite contains invalid MidPlayer settings.");
            if (!TryReadLegacy(fullLegacyPath, out byte[]? currentBytes, out string? sourceError, out bool sourceMissing))
            {
                if (sourceMissing) return new(LegacyImportState.DatabaseAlreadyPresent, null);
                RecordConflict(databasePath, fullLegacyPath, "unreadable", sourceError ?? "Legacy settings could not be read.");
                return new(LegacyImportState.Conflict, sourceError);
            }
            string hash = Sha256(currentBytes!);
            if (existing.LegacySourcePath is not null && existing.LegacySourceHash is not null
                && PathEquals(existing.LegacySourcePath, fullLegacyPath)
                && string.Equals(existing.LegacySourceHash, hash, StringComparison.OrdinalIgnoreCase))
            {
                bool archived = TryArchive(databasePath, fullLegacyPath, hash, out string? archiveError);
                return new(LegacyImportState.DatabaseAlreadyPresent, archived ? null : archiveError);
            }
            RecordConflict(databasePath, fullLegacyPath, hash,
                "A database row already exists and the legacy JSON does not match its recorded import source.");
            return new(LegacyImportState.Conflict, null);
        }

        if (!TryReadLegacy(fullLegacyPath, out byte[]? bytes, out string? error, out bool legacyMissing))
            return legacyMissing
                ? new(LegacyImportState.LegacyMissing, null)
                : new(LegacyImportState.Failed, error);

        string normalized;
        try { normalized = normalizeLegacyPayload(bytes!); }
        catch (Exception ex) { return new(LegacyImportState.Failed, ex.Message); }
        string sourceHash = Sha256(bytes!);
        if (!TryInsertImported(databasePath, fullLegacyPath, sourceHash, normalized, out bool inserted, out StoredRow? racedRow, out error))
            return new(LegacyImportState.Failed, error);
        if (!inserted)
        {
            if (racedRow is null) return new(LegacyImportState.Failed, "Concurrent import row could not be read.");
            if (!validateStoredPayload(racedRow.Payload)) return new(LegacyImportState.Failed, "Concurrent SQLite settings payload is invalid.");
            if (racedRow.LegacySourcePath is not null && racedRow.LegacySourceHash is not null
                && PathEquals(racedRow.LegacySourcePath, fullLegacyPath)
                && string.Equals(racedRow.LegacySourceHash, sourceHash, StringComparison.OrdinalIgnoreCase))
            {
                bool archived = TryArchive(databasePath, fullLegacyPath, sourceHash, out string? archiveError);
                return new(LegacyImportState.DatabaseAlreadyPresent, archived ? null : archiveError);
            }
            RecordConflict(databasePath, fullLegacyPath, sourceHash,
                "A database row was created while importing a different legacy source.");
            return new(LegacyImportState.Conflict, null);
        }

        bool sourceArchived = TryArchive(databasePath, fullLegacyPath, sourceHash, out string? backupError);
        return new(LegacyImportState.Imported, sourceArchived ? null : backupError);
    }

    private static bool TryReadRow(string databasePath, out StoredRow? row, out string? error)
    {
        row = null;
        try
        {
            using NativeDatabase database = Open(databasePath);
            EnsureSchema(database.Handle);
            IntPtr statement = Prepare(database.Handle, $"""
                SELECT payload_json, legacy_source_path, legacy_source_sha256
                FROM {EntriesTable} WHERE data_id = ?1;
                """);
            try
            {
                BindText(database.Handle, statement, 1, DataId);
                int result = sqlite3_step(statement);
                if (result == SqliteDone) { error = null; return true; }
                if (result != SqliteRow) Check(database.Handle, result, "Reading MidPlayer settings row");
                row = new StoredRow(ReadColumnText(statement, 0), ReadColumnNullableText(statement, 1), ReadColumnNullableText(statement, 2));
                error = null;
                return true;
            }
            finally { sqlite3_finalize(statement); }
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    private static bool TryInsertImported(string databasePath, string sourcePath, string sourceHash,
        string payload, out bool inserted, out StoredRow? racedRow, out string? error)
    {
        inserted = false;
        racedRow = null;
        try
        {
            using NativeDatabase database = Open(databasePath);
            EnsureSchema(database.Handle);
            Execute(database.Handle, "BEGIN IMMEDIATE;");
            try
            {
                IntPtr statement = Prepare(database.Handle, $"""
                    INSERT OR IGNORE INTO {EntriesTable}
                        (data_id, payload_json, updated_utc, legacy_source_path, legacy_source_sha256, legacy_imported_utc)
                    VALUES (?1, ?2, ?3, ?4, ?5, ?6);
                    """);
                try
                {
                    string now = DateTime.UtcNow.ToString("O");
                    BindText(database.Handle, statement, 1, DataId);
                    BindText(database.Handle, statement, 2, payload);
                    BindText(database.Handle, statement, 3, now);
                    BindText(database.Handle, statement, 4, sourcePath);
                    BindText(database.Handle, statement, 5, sourceHash);
                    BindText(database.Handle, statement, 6, now);
                    StepDone(database.Handle, statement, "Importing MidPlayer settings");
                    inserted = sqlite3_changes(database.Handle) == 1;
                }
                finally { sqlite3_finalize(statement); }
                if (!inserted) racedRow = ReadRow(database.Handle);
                Execute(database.Handle, "COMMIT;");
            }
            catch
            {
                try { Execute(database.Handle, "ROLLBACK;"); } catch { }
                throw;
            }
            error = null;
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    private static StoredRow? ReadRow(IntPtr database)
    {
        IntPtr statement = Prepare(database, $"""
            SELECT payload_json, legacy_source_path, legacy_source_sha256
            FROM {EntriesTable} WHERE data_id = ?1;
            """);
        try
        {
            BindText(database, statement, 1, DataId);
            int result = sqlite3_step(statement);
            if (result == SqliteDone) return null;
            if (result != SqliteRow) Check(database, result, "Reading concurrent MidPlayer settings row");
            return new StoredRow(ReadColumnText(statement, 0), ReadColumnNullableText(statement, 1), ReadColumnNullableText(statement, 2));
        }
        finally { sqlite3_finalize(statement); }
    }

    private static bool TryReadLegacy(string path, out byte[]? bytes, out string? error, out bool missing)
    {
        bytes = null;
        missing = false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 64L * 1024 * 1024) throw new InvalidDataException("MidPlayer settings JSON exceeds 64 MiB.");
            byte[] content = new byte[checked((int)stream.Length)];
            stream.ReadExactly(content);
            if (stream.Length != content.Length) throw new InvalidDataException("MidPlayer settings JSON changed while being read.");
            bytes = content;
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
        catch (Exception ex) { error = ex.Message; return false; }
    }

    private static bool TryArchive(string databasePath, string sourcePath, string importedHash, out string? error)
    {
        error = null;
        if (!TryReadLegacy(sourcePath, out byte[]? current, out error, out bool sourceMissing))
        {
            if (sourceMissing) return true;
            RecordConflict(databasePath, sourcePath, "unreadable", error ?? "Legacy settings could not be read before backup.");
            return false;
        }
        string currentHash = Sha256(current!);
        if (!string.Equals(currentHash, importedHash, StringComparison.OrdinalIgnoreCase))
        {
            error = "MidPlayer settings JSON changed after import; the source was kept and recorded as a conflict.";
            RecordConflict(databasePath, sourcePath, currentHash, error);
            return false;
        }
        for (int index = 0; index < 10000; index++)
        {
            string backupPath = index == 0 ? sourcePath + ".bak" : sourcePath + $".bak.{index}";
            if (File.Exists(backupPath)) continue;
            try { File.Move(sourcePath, backupPath, overwrite: false); return true; }
            catch (IOException ex) when (File.Exists(backupPath)) { error = ex.Message; }
            catch (Exception ex) { error = ex.Message; return false; }
        }
        error ??= "No unused sequential backup name was available.";
        return false;
    }

    private static void RecordConflict(string databasePath, string sourcePath, string hash, string reason)
    {
        try
        {
            using NativeDatabase database = Open(databasePath);
            EnsureSchema(database.Handle);
            Execute(database.Handle, "BEGIN IMMEDIATE;");
            try
            {
                IntPtr statement = Prepare(database.Handle, $"""
                    INSERT INTO {ConflictsTable} (data_id, legacy_source_path, observed_sha256, detected_utc, reason)
                    VALUES (?1, ?2, ?3, ?4, ?5)
                    ON CONFLICT(data_id, legacy_source_path, observed_sha256) DO UPDATE SET
                        detected_utc = excluded.detected_utc, reason = excluded.reason;
                    """);
                try
                {
                    BindText(database.Handle, statement, 1, DataId);
                    BindText(database.Handle, statement, 2, sourcePath);
                    BindText(database.Handle, statement, 3, hash);
                    BindText(database.Handle, statement, 4, DateTime.UtcNow.ToString("O"));
                    BindText(database.Handle, statement, 5, reason);
                    StepDone(database.Handle, statement, "Recording MidPlayer migration conflict");
                }
                finally { sqlite3_finalize(statement); }
                Execute(database.Handle, "COMMIT;");
            }
            catch { try { Execute(database.Handle, "ROLLBACK;"); } catch { } throw; }
        }
        catch { }
    }

    private static void EnsureSchema(IntPtr database)
        => Execute(database, $"""
            CREATE TABLE IF NOT EXISTS {EntriesTable} (
                data_id TEXT NOT NULL PRIMARY KEY, payload_json TEXT NOT NULL, updated_utc TEXT NOT NULL,
                legacy_source_path TEXT NULL, legacy_source_sha256 TEXT NULL, legacy_imported_utc TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS {ConflictsTable} (
                data_id TEXT NOT NULL, legacy_source_path TEXT NOT NULL, observed_sha256 TEXT NOT NULL,
                detected_utc TEXT NOT NULL, reason TEXT NOT NULL,
                PRIMARY KEY (data_id, legacy_source_path, observed_sha256)
            );
            """);

    private static NativeDatabase Open(string databasePath)
    {
        string fullPath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        int result = sqlite3_open_v2(Utf8Z(fullPath), out IntPtr database, OpenReadWrite | OpenCreate, IntPtr.Zero);
        if (result != SqliteOk)
        {
            string message = GetError(database);
            if (database != IntPtr.Zero) sqlite3_close_v2(database);
            throw new IOException($"SQLite open failed ({result}): {message}");
        }
        return new NativeDatabase(database);
    }

    private static void Execute(IntPtr database, string sql)
    {
        IntPtr statement = Prepare(database, sql);
        try { StepDone(database, statement, sql); }
        finally { sqlite3_finalize(statement); }
    }

    private static IntPtr Prepare(IntPtr database, string sql)
    {
        int result = sqlite3_prepare_v2(database, Utf8Z(sql), -1, out IntPtr statement, IntPtr.Zero);
        if (result != SqliteOk) throw new IOException($"SQLite prepare failed ({result}): {GetError(database)}");
        return statement;
    }

    private static void StepDone(IntPtr database, IntPtr statement, string operation)
    {
        int result = sqlite3_step(statement);
        if (result != SqliteDone) Check(database, result, operation);
    }

    private static void Check(IntPtr database, int result, string operation)
    {
        if (result != SqliteOk) throw new IOException($"{operation} failed ({result}): {GetError(database)}");
    }

    private static void BindText(IntPtr database, IntPtr statement, int index, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        int result = sqlite3_bind_text(statement, index, bytes, bytes.Length, SqliteTransient);
        Check(database, result, "Binding SQLite text");
    }

    private static string ReadColumnText(IntPtr statement, int index)
        => ReadColumnNullableText(statement, index) ?? throw new InvalidDataException("SQLite text column was null.");

    private static string? ReadColumnNullableText(IntPtr statement, int index)
    {
        IntPtr pointer = sqlite3_column_text(statement, index);
        int length = sqlite3_column_bytes(statement, index);
        if (pointer == IntPtr.Zero) return null;
        byte[] bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, length);
        return Encoding.UTF8.GetString(bytes);
    }

    private static byte[] Utf8Z(string value) => Encoding.UTF8.GetBytes(value + "\0");
    private static string GetError(IntPtr database)
        => database == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUTF8(sqlite3_errmsg(database)) ?? string.Empty;
    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static bool PathEquals(string left, string right)
        => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private sealed record StoredRow(string Payload, string? LegacySourcePath, string? LegacySourceHash);
    internal enum LegacyImportState { LegacyMissing, Imported, DatabaseAlreadyPresent, Conflict, Failed }
    internal sealed record LegacyImportResult(LegacyImportState State, string? Error);

    private sealed class NativeDatabase(IntPtr handle) : IDisposable
    {
        internal IntPtr Handle { get; } = handle;
        public void Dispose() { if (Handle != IntPtr.Zero) sqlite3_close_v2(Handle); }
    }

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] filename, out IntPtr database, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr database, byte[] sql, int byteCount, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close_v2(IntPtr database);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] value, int byteCount, IntPtr destructor);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int index);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_bytes(IntPtr statement, int index);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_changes(IntPtr database);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr database);
}
