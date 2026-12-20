using System.Text.Json;
using Microsoft.Data.Sqlite;
using MidFD.Services;
using SqliteConnection = Microsoft.Data.Sqlite.SqliteConnection;
using SqliteConnectionStringBuilder = Microsoft.Data.Sqlite.SqliteConnectionStringBuilder;
using SqliteOpenMode = Microsoft.Data.Sqlite.SqliteOpenMode;
using SqliteTransaction = Microsoft.Data.Sqlite.SqliteTransaction;

namespace MidFD.Configuration;

public sealed class SettingsSqliteStore
{
    private const int SchemaVersion = 1;
    public const int CurrentPayloadVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _dbPath;
    private readonly string _legacyJsonPath;
    private readonly string _connectionString;
    private readonly string _backupDirectory;
    private string? _lastKnownPayloadHash;

    public SettingsSqliteStore(string dbPath, string legacyJsonPath, string? backupDirectory = null)
    {
        _dbPath = Path.GetFullPath(dbPath);
        _legacyJsonPath = Path.GetFullPath(legacyJsonPath);
        _backupDirectory = Path.GetFullPath(backupDirectory ?? Path.Combine(Path.GetDirectoryName(_dbPath) ?? AppContext.BaseDirectory, "Backups"));
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    public SettingsLoadResult Load()
    {
        try
        {
            PathProbeState dbState = ProbePathState(_dbPath);
            if (dbState == PathProbeState.Inaccessible)
            {
                return CreateRecoveryFailedResult(SettingsLoadStatus.IoFailure, protectPrimaryPayload: true);
            }

            if (dbState == PathProbeState.Exists)
            {
                SettingsLoadResult result;
                try
                {
                    using (SqliteConnection readConnection = OpenReadOnlyConnection())
                    {
                        result = TryLoadFromSqlite(readConnection) ?? CreateRecoveryFailedResult(SettingsLoadStatus.Corrupt, protectPrimaryPayload: true);
                    }
                }
                catch (Exception primaryException)
                {
                    result = CreateRecoveryFailedResult(
                        ClassifyLoadFailure(primaryException),
                        protectPrimaryPayload: true);
                }
                if (result.CanWritePrimary)
                {
                    _lastKnownPayloadHash = TryReadPayloadHash(_dbPath);
                    return result;
                }

                SettingsLoadResult? recovered = TryLoadBackupOrDefault(result);
                if (recovered != null)
                {
                    return recovered.PrimaryPayloadProtected && !recovered.RecoveredFromBackup
                        ? recovered with
                        {
                            Metadata = new SettingsManager.SettingsLoadMetadata { LoadKind = SettingsManager.SettingsLoadKind.RecoveryFailed }
                        }
                        : recovered;
                }

                return result.PrimaryPayloadProtected
                    ? result with
                    {
                        Metadata = new SettingsManager.SettingsLoadMetadata { LoadKind = SettingsManager.SettingsLoadKind.RecoveryFailed }
                    }
                    : result;
            }

            PathProbeState backupDirState = ProbePathState(_backupDirectory);
            if (backupDirState == PathProbeState.Inaccessible)
            {
                return CreateRecoveryFailedResult(SettingsLoadStatus.IoFailure, protectPrimaryPayload: true);
            }

            SettingsLoadResult? missingPrimaryRecovery = TryLoadBackupOrDefault(null);
            if (missingPrimaryRecovery != null) return missingPrimaryRecovery;
            PathProbeState legacyJsonState = ProbePathState(_legacyJsonPath);
            if (legacyJsonState == PathProbeState.Inaccessible)
            {
                return CreateRecoveryFailedResult(SettingsLoadStatus.IoFailure, protectPrimaryPayload: true);
            }
            if (legacyJsonState == PathProbeState.NotFound && EnumerateBackupPaths().Any())
            {
                return CreateRecoveryFailedResult(SettingsLoadStatus.Corrupt, protectPrimaryPayload: true);
            }

            if (legacyJsonState == PathProbeState.Exists)
            {
                string json = JsonResourceSafety.ReadValidatedJsonFile(_legacyJsonPath);
                AppSettings? legacy = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (legacy == null) throw new JsonException("Legacy settings payload is empty.");
                legacy.NormalizeChildren();
                if (ProbePathState(_dbPath) != PathProbeState.NotFound)
                {
                    return CreateRecoveryFailedResult(SettingsLoadStatus.IoFailure, protectPrimaryPayload: true);
                }
                SettingsLoadResult result;
                using (SqliteConnection legacyConnection = OpenInitializedConnection())
                {
                    result = ImportLegacyJson(legacyConnection, legacy, json);
                }
                try
                {
                    using SqliteConnection verifyConnection = OpenReadOnlyConnection();
                    if (TryLoadFromSqlite(verifyConnection) is not { CanWritePrimary: true })
                    {
                        throw new IOException("Legacy settings import verification failed.");
                    }
                }
                catch
                {
                    // Safe to remove only because we verified _dbPath did not exist before migration.
                    DeleteIfExists(_dbPath);
                    throw;
                }
                _lastKnownPayloadHash = TryReadPayloadHash(_dbPath);
                try { MoveLegacyJsonToBackup(); }
                catch (Exception backupException)
                {
                    LogService.Warn($"Legacy settings backup move failed. Path={_legacyJsonPath} Error={backupException.Message}");
                }
                return result;
            }

            return new SettingsLoadResult(
                new AppSettings(),
                new SettingsManager.SettingsLoadMetadata { LoadKind = SettingsManager.SettingsLoadKind.TrueFirstLaunch },
                SettingsLoadStatus.NotFound,
                CanWritePrimary: false);
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to load settings from SQLite. Path={_dbPath}", ex);
            return CreateRecoveryFailedResult(ClassifyLoadFailure(ex), protectPrimaryPayload: true);
        }
    }

    public SettingsSaveResult TrySave(
        AppSettings settings,
        SettingsManager.SettingsLoadMetadata metadata,
        bool allowProtectedReplacement = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(metadata);

        settings.Input ??= new InputSettings();
        settings.Input.NormalizeCommandReferences();

        string tempPath = _dbPath + ".tmp-" + Guid.NewGuid().ToString("N");
        string snapshotPath = tempPath + ".backup";
        try
        {
            using (SqliteConnection connection = OpenInitializedConnection(tempPath, useWal: false))
            using (SqliteTransaction transaction = connection.BeginTransaction())
            {
                UpsertState(connection, transaction, settings, metadata, sourceJsonPath: null);
                transaction.Commit();
            }
            ValidateSettingsDb(tempPath);
            EnsurePrimaryReadyForReplace(_dbPath, allowProtectedReplacement, _lastKnownPayloadHash);
            AtomicReplace(tempPath, _dbPath);
            _lastKnownPayloadHash = TryReadPayloadHash(_dbPath);

            BackupGenerationStatus backupStatus = CreateAndRotateBackup(_dbPath, snapshotPath);
            if (backupStatus == BackupGenerationStatus.Success)
            {
                return new SettingsSaveResult(SettingsSaveStatus.Success, _dbPath, string.Empty, null, true);
            }
            return new SettingsSaveResult(
                backupStatus == BackupGenerationStatus.RotationFailed ? SettingsSaveStatus.PrimarySavedBackupRotationFailed : SettingsSaveStatus.PrimarySavedBackupFailed,
                _dbPath,
                "設定は保存されましたが、バックアップ更新に失敗しました。",
                "Primary settings DB was saved; backup generation did not complete.",
                false);
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to save settings to SQLite. Path={_dbPath}", ex);
            return CreateSaveFailure(ex);
        }
        finally
        {
            DeleteTemporaryFile(tempPath);
            DeleteTemporaryFile(snapshotPath);
        }
    }

    public SettingsTransferResult Export(string targetPath, AppSettings settings, SettingsManager.SettingsLoadMetadata metadata)
    {
        try
        {
            JsonResourceSafety.WriteJsonAtomically(Path.GetFullPath(targetPath), stream =>
            {
                using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, MaxDepth = JsonResourceSafety.MaxDepth });
                writer.WriteStartObject();
                writer.WriteNumber(nameof(SettingsTransferDocument.FormatVersion), 1);
                writer.WriteNumber(nameof(SettingsTransferDocument.PayloadVersion), CurrentPayloadVersion);
                writer.WritePropertyName(nameof(SettingsTransferDocument.Settings));
                JsonSerializer.Serialize(writer, settings, JsonOptions);
                writer.WriteEndObject();
                writer.Flush();
            });
            return new SettingsTransferResult(true, string.Empty, null, settings);
        }
        catch (Exception ex)
        {
            return new SettingsTransferResult(false, "設定をエクスポートできませんでした。", ex.Message, null);
        }
    }

    public SettingsTransferResult Import(string sourcePath)
    {
        try
        {
            string json = JsonResourceSafety.ReadValidatedJsonFile(Path.GetFullPath(sourcePath));
            ReadTransferHeader(json, out int formatVersion, out int payloadVersion, out bool settingsPresent);
            if (formatVersion != 1 || !settingsPresent)
            {
                throw new JsonException("Unsupported settings transfer document.");
            }

            PayloadVersionDecision payloadDecision = EvaluatePayloadVersion(payloadVersion);
            if (!payloadDecision.IsSupported)
            {
                return new SettingsTransferResult(
                    false,
                    $"未対応の設定形式です。検出PayloadVersion={payloadVersion}、対応PayloadVersion={CurrentPayloadVersion}。",
                    $"PayloadVersion={payloadVersion}; supported={CurrentPayloadVersion}; status={payloadDecision.Status}",
                    null,
                    false,
                    payloadVersion,
                    CurrentPayloadVersion,
                    payloadDecision.Status);
            }

            SettingsTransferDocument document = JsonSerializer.Deserialize<SettingsTransferDocument>(json, JsonOptions)
                ?? throw new JsonException("Settings transfer document is empty.");
            if (document.FormatVersion != 1 || document.Settings.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                throw new JsonException("Unsupported settings transfer document.");
            }

            AppSettings settings = document.Settings.Deserialize<AppSettings>(JsonOptions)
                ?? throw new JsonException("Settings transfer payload is empty.");
            settings.NormalizeChildren();
            return new SettingsTransferResult(true, string.Empty, null, settings);
        }
        catch (Exception ex)
        {
            return new SettingsTransferResult(false, "設定をインポートできませんでした。", ex.Message, null);
        }
    }

    private static void ReadTransferHeader(string json, out int formatVersion, out int payloadVersion, out bool settingsPresent)
    {
        formatVersion = 0;
        payloadVersion = 0;
        settingsPresent = false;
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(json);
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = JsonResourceSafety.MaxDepth });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("Settings transfer document must be an object.");

        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1)
                continue;

            string? propertyName = reader.GetString();
            if (!reader.Read()) throw new JsonException("Settings transfer property has no value.");
            if (string.Equals(propertyName, nameof(SettingsTransferDocument.FormatVersion), StringComparison.OrdinalIgnoreCase))
            {
                if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out formatVersion))
                    throw new JsonException("FormatVersion must be an integer.");
            }
            else if (string.Equals(propertyName, nameof(SettingsTransferDocument.PayloadVersion), StringComparison.OrdinalIgnoreCase))
            {
                if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out payloadVersion))
                    throw new JsonException("PayloadVersion must be an integer.");
            }
            else if (string.Equals(propertyName, nameof(SettingsTransferDocument.Settings), StringComparison.OrdinalIgnoreCase))
            {
                settingsPresent = reader.TokenType is not (JsonTokenType.Null or JsonTokenType.None);
            }
        }
    }

    private SettingsLoadResult ImportLegacyJson(SqliteConnection connection, AppSettings settings, string json)
    {
        SettingsManager.SettingsLoadMetadata metadata = SettingsManager.ExtractLoadMetadata(json);
        metadata.LoadKind = SettingsManager.SettingsLoadKind.NormalPrimary;

        using SqliteTransaction transaction = connection.BeginTransaction();
        UpsertState(connection, transaction, settings, metadata, _legacyJsonPath);
        transaction.Commit();

        return new SettingsLoadResult(settings, metadata, SettingsLoadStatus.Success, CanWritePrimary: true);
    }

    private SettingsLoadResult? TryLoadFromSqlite(SqliteConnection connection)
    {
        ValidateSettingsStructure(connection);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT schema_version, payload_version, payload_json, is_profile_explicit, is_mouse_gestures_explicit
            FROM settings_state
            WHERE id = 1;
            """;

        using SqliteDataReader reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        int schemaVersion = reader.GetInt32(0);
        if (schemaVersion != SchemaVersion)
        {
            throw new SettingsVersionException($"Unsupported settings schema version: {schemaVersion}");
        }

        int payloadVersion = reader.GetInt32(1);
        var metadata = new SettingsManager.SettingsLoadMetadata
        {
            IsProfileExplicit = reader.GetInt32(3) != 0,
            IsMouseGesturesExplicit = reader.GetInt32(4) != 0,
            LoadKind = SettingsManager.SettingsLoadKind.NormalPrimary
        };

        PayloadVersionDecision payloadDecision = EvaluatePayloadVersion(payloadVersion);
        if (!payloadDecision.IsSupported)
        {
            return new SettingsLoadResult(
                new AppSettings(),
                metadata,
                SettingsLoadStatus.PayloadVersionMismatch,
                false,
                PayloadVersion: payloadVersion,
                PayloadStatus: payloadDecision.Status,
                PrimaryPayloadProtected: true,
                ProtectedPrimaryPayloadVersion: payloadVersion,
                ProtectedPrimaryPayloadStatus: payloadDecision.Status);
        }

        string payloadJson = reader.GetString(2);
        AppSettings settings = JsonSerializer.Deserialize<AppSettings>(payloadJson, JsonOptions) ?? new AppSettings();
        settings.NormalizeChildren();
        return new SettingsLoadResult(
            settings,
            metadata,
            SettingsLoadStatus.Success,
            true,
            PayloadVersion: payloadVersion,
            PayloadStatus: payloadDecision.Status);
    }

    private static void ValidateSettingsStructure(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(settings_state);";
        using SqliteDataReader reader = command.ExecuteReader();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read()) columns.Add(reader.GetString(1));
        string[] required = { "id", "schema_version", "payload_version", "payload_json", "is_profile_explicit", "is_mouse_gestures_explicit" };
        if (required.Any(column => !columns.Contains(column)))
        {
            throw new SettingsStructureException("settings_state table structure is invalid.");
        }
    }

    private void UpsertState(
        SqliteConnection connection,
        SqliteTransaction transaction,
        AppSettings settings,
        SettingsManager.SettingsLoadMetadata metadata,
        string? sourceJsonPath)
    {
        string payloadJson = JsonSerializer.Serialize(settings, JsonOptions);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO settings_state (
                id,
                schema_version,
                payload_version,
                payload_json,
                is_profile_explicit,
                is_mouse_gestures_explicit,
                imported_from_json_path,
                backup_json_path,
                imported_at_utc,
                updated_at_utc
            )
            VALUES (
                1,
                $schema_version,
                $payload_version,
                $payload_json,
                $is_profile_explicit,
                $is_mouse_gestures_explicit,
                $imported_from_json_path,
                $backup_json_path,
                $imported_at_utc,
                $updated_at_utc
            )
            ON CONFLICT(id) DO UPDATE SET
                schema_version = excluded.schema_version,
                payload_version = excluded.payload_version,
                payload_json = excluded.payload_json,
                is_profile_explicit = excluded.is_profile_explicit,
                is_mouse_gestures_explicit = excluded.is_mouse_gestures_explicit,
                imported_from_json_path = excluded.imported_from_json_path,
                backup_json_path = excluded.backup_json_path,
                imported_at_utc = excluded.imported_at_utc,
                updated_at_utc = excluded.updated_at_utc;
            """;
        command.Parameters.AddWithValue("$schema_version", SchemaVersion);
        command.Parameters.AddWithValue("$payload_version", CurrentPayloadVersion);
        command.Parameters.AddWithValue("$payload_json", payloadJson);
        command.Parameters.AddWithValue("$is_profile_explicit", metadata.IsProfileExplicit ? 1 : 0);
        command.Parameters.AddWithValue("$is_mouse_gestures_explicit", metadata.IsMouseGesturesExplicit ? 1 : 0);
        command.Parameters.AddWithValue("$imported_from_json_path", string.IsNullOrWhiteSpace(sourceJsonPath) ? DBNull.Value : sourceJsonPath);
        command.Parameters.AddWithValue("$backup_json_path", DBNull.Value);
        command.Parameters.AddWithValue("$imported_at_utc", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$updated_at_utc", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    private SqliteConnection OpenInitializedConnection(string? dbPath = null, bool useWal = false)
    {
        dbPath ??= _dbPath;
        string? directory = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
        var connection = new SqliteConnection(connectionString);
        connection.Open();

        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = $"""
                PRAGMA journal_mode={(useWal ? "WAL" : "DELETE")};
                PRAGMA synchronous=NORMAL;
                """;
            pragma.ExecuteNonQuery();
        }

        InitializeSchema(connection);
        return connection;
    }

    private SqliteConnection OpenReadOnlyConnection(string? dbPath = null)
    {
        dbPath ??= _dbPath;
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private IEnumerable<string> EnumerateBackupPaths()
    {
        if (!Directory.Exists(_backupDirectory)) yield break;
        foreach (string path in Directory.EnumerateFiles(_backupDirectory, "settings-*.db")
                     .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase))
        {
            yield return path;
        }
    }

    private SettingsLoadResult? TryLoadBackupOrDefault(SettingsLoadResult? primaryResult)
    {
        SettingsLoadResult? firstUnsupportedPayload = null;
        foreach (string backupPath in EnumerateBackupPaths())
        {
            try
            {
                using SqliteConnection backupConnection = OpenReadOnlyConnection(backupPath);
                SettingsLoadResult? backupResult = TryLoadFromSqlite(backupConnection);
                if (backupResult is { CanWritePrimary: true })
                {
                    backupResult.Metadata.LoadKind = SettingsManager.SettingsLoadKind.RecoveredFromBackup;
                    return backupResult with
                    {
                        Status = SettingsLoadStatus.RecoveredFromBackup,
                        CanWritePrimary = false,
                        RecoveredFromBackup = true,
                        PrimaryPayloadProtected = primaryResult?.PrimaryPayloadProtected == true,
                        ProtectedPrimaryPayloadVersion = primaryResult?.ProtectedPrimaryPayloadVersion,
                        ProtectedPrimaryPayloadStatus = primaryResult?.ProtectedPrimaryPayloadStatus ?? SettingsPayloadVersionStatus.Unknown
                    };
                }

                if (backupResult?.PrimaryPayloadProtected == true && firstUnsupportedPayload == null)
                {
                    firstUnsupportedPayload = backupResult;
                }
            }
            catch (Exception backupException)
            {
                LogService.Warn($"Settings backup validation failed. Path={backupPath} Error={backupException.Message}");
            }
        }

        if (primaryResult != null)
        {
            return primaryResult;
        }

        return firstUnsupportedPayload is { } unsupported
            ? unsupported with
            {
                Metadata = new SettingsManager.SettingsLoadMetadata { LoadKind = SettingsManager.SettingsLoadKind.RecoveryFailed },
                Settings = new AppSettings()
            }
            : null;
    }

    private static SettingsLoadResult CreateRecoveryFailedResult(SettingsLoadStatus status, bool protectPrimaryPayload = false)
    {
        return new SettingsLoadResult(
            new AppSettings(),
            new SettingsManager.SettingsLoadMetadata { LoadKind = SettingsManager.SettingsLoadKind.RecoveryFailed },
            status,
            CanWritePrimary: false,
            PrimaryPayloadProtected: protectPrimaryPayload);
    }

    private BackupGenerationStatus CreateAndRotateBackup(string sourcePath, string snapshotPath)
    {
        try
        {
            using (SqliteConnection source = OpenReadOnlyConnection(sourcePath))
            using (SqliteConnection target = new(new SqliteConnectionStringBuilder { DataSource = snapshotPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString()))
            {
                target.Open();
                source.BackupDatabase(target);
            }
            ValidateSettingsDb(snapshotPath);

            Directory.CreateDirectory(_backupDirectory);
            DeleteIfExists(GetBackupPath(5));
            for (int generation = 5; generation >= 1; generation--)
            {
                string path = GetBackupPath(generation);
                if (generation == 5) continue;
                if (File.Exists(path)) File.Move(path, GetBackupPath(generation + 1), true);
            }
            AtomicReplace(snapshotPath, GetBackupPath(1));
            return BackupGenerationStatus.Success;
        }
        catch (Exception ex)
        {
            LogService.Warn($"Settings backup generation failed. Path={_dbPath} Error={ex.Message}");
            return File.Exists(GetBackupPath(1)) ? BackupGenerationStatus.RotationFailed : BackupGenerationStatus.SnapshotFailed;
        }
    }

    private void ValidateSettingsDb(string path)
    {
        using SqliteConnection connection = OpenReadOnlyConnection(path);
        if (TryLoadFromSqlite(connection) is not { CanWritePrimary: true })
        {
            throw new IOException($"Settings DB validation failed. Path={path}");
        }
    }

    private string GetBackupPath(int generation) => Path.Combine(_backupDirectory, $"settings-{generation:000}.db");

    private void MoveLegacyJsonToBackup()
    {
        string backupPath = _legacyJsonPath + ".bak";
        if (!File.Exists(_legacyJsonPath)) return;
        File.Move(_legacyJsonPath, backupPath, true);
    }

    private enum PathProbeState
    {
        NotFound,
        Exists,
        Inaccessible
    }

    private static PathProbeState ProbePathState(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return PathProbeState.Exists;
        }
        catch (FileNotFoundException)
        {
            return PathProbeState.NotFound;
        }
        catch (DirectoryNotFoundException)
        {
            return PathProbeState.NotFound;
        }
        catch
        {
            return PathProbeState.Inaccessible;
        }
    }

    private static string? TryReadPayloadHash(string dbPath)
    {
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT payload_json FROM settings_state WHERE id = 1;";
            string? payload = Convert.ToString(cmd.ExecuteScalar());
            return payload is null
                ? null
                : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload)));
        }
        catch
        {
            return null;
        }
    }

    private static void EnsurePrimaryReadyForReplace(
        string targetDbPath,
        bool allowCorruptReplacement,
        string? expectedPayloadHash)
    {
        PathProbeState dbState = ProbePathState(targetDbPath);
        if (dbState == PathProbeState.NotFound)
        {
            return;
        }
        if (dbState == PathProbeState.Inaccessible)
        {
            throw new IOException($"Primary settings DB is inaccessible; aborting replacement. Path={targetDbPath}");
        }

        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = targetDbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString();
        string journalMode;
        try
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            // Detect logical concurrent commits made after our last load/save (immune to physical WAL checkpoint changes).
            if (!allowCorruptReplacement && expectedPayloadHash is not null)
            {
                using var hashCmd = connection.CreateCommand();
                hashCmd.CommandText = "SELECT payload_json FROM settings_state WHERE id = 1;";
                string? currentPayload = Convert.ToString(hashCmd.ExecuteScalar());
                string? currentHash = currentPayload is null
                    ? null
                    : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(currentPayload)));
                if (!string.Equals(expectedPayloadHash, currentHash, StringComparison.Ordinal))
                {
                    throw new IOException($"Settings DB was modified by another writer after load; aborting stale save to preserve committed data. Path={targetDbPath}");
                }
            }

            using (var modeCmd = connection.CreateCommand())
            {
                modeCmd.CommandText = "PRAGMA journal_mode;";
                journalMode = Convert.ToString(modeCmd.ExecuteScalar())?.Trim().ToLowerInvariant() ?? string.Empty;
            }

            if (!string.Equals(journalMode, "wal", StringComparison.Ordinal))
            {
                return;
            }

            // Flush WAL commits cleanly before replacing the main DB file.
            using (var cpCmd = connection.CreateCommand())
            {
                cpCmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                using SqliteDataReader reader = cpCmd.ExecuteReader();
                if (!reader.Read())
                {
                    throw new IOException($"WAL checkpoint returned no status row; aborting DB replacement. Path={targetDbPath}");
                }

                int busy = reader.IsDBNull(0) ? 1 : reader.GetInt32(0);
                int logFrames = reader.IsDBNull(1) ? -1 : reader.GetInt32(1);
                int checkpointedFrames = reader.IsDBNull(2) ? -1 : reader.GetInt32(2);
                if (busy != 0 || logFrames < 0 || checkpointedFrames < logFrames)
                {
                    throw new IOException($"WAL checkpoint incomplete (busy={busy}, log={logFrames}, checkpointed={checkpointedFrames}); aborting DB replacement. Path={targetDbPath}");
                }
            }

            using (var switchCmd = connection.CreateCommand())
            {
                switchCmd.CommandText = "PRAGMA journal_mode=DELETE;";
                string switched = Convert.ToString(switchCmd.ExecuteScalar())?.Trim().ToLowerInvariant() ?? string.Empty;
                if (!string.Equals(switched, "delete", StringComparison.Ordinal))
                {
                    throw new IOException($"Failed to switch SQLite journal_mode from WAL to DELETE (got '{switched}'). Path={targetDbPath}");
                }
            }
        }
        catch (SqliteException ex) when (allowCorruptReplacement && ex.SqliteErrorCode is 11 or 26)
        {
            // Explicit recovery may replace only genuinely corrupt/non-DB files (SQLITE_CORRUPT=11, SQLITE_NOTADB=26)
            // and only when no unrecovered WAL sidecar exists. BUSY/LOCKED/IOERR are never treated as corrupt.
            if (ProbePathState(targetDbPath + "-wal") != PathProbeState.NotFound)
            {
                throw;
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true, EntryPoint = "MoveFileExW")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool MoveFileExWNative(string existingFileName, string newFileName, uint flags);

    private static void AtomicReplace(string sourcePath, string targetPath)
    {
        string? directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        if (File.Exists(targetPath))
        {
            const uint MoveFileReplaceExisting = 0x1;
            if (!MoveFileExWNative(sourcePath, targetPath, MoveFileReplaceExisting))
            {
                int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                throw new IOException($"Failed to replace SQLite DB (Win32 {error}). Path={targetPath}");
            }
        }
        else
        {
            File.Move(sourcePath, targetPath);
        }
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static void DeleteTemporaryFile(string path)
    {
        try
        {
            DeleteIfExists(path);
            DeleteIfExists(path + "-wal");
            DeleteIfExists(path + "-shm");
        }
        catch (Exception ex)
        {
            LogService.Warn($"Settings temporary cleanup failed. Path={path} Error={ex.Message}");
        }
    }

    private static void InitializeSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS settings_state (
                id INTEGER PRIMARY KEY CHECK(id = 1),
                schema_version INTEGER NOT NULL,
                payload_version INTEGER NOT NULL,
                payload_json TEXT NOT NULL,
                is_profile_explicit INTEGER NOT NULL,
                is_mouse_gestures_explicit INTEGER NOT NULL,
                imported_from_json_path TEXT,
                backup_json_path TEXT,
                imported_at_utc TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private SettingsSaveResult CreateSaveFailure(Exception ex)
    {
        SettingsSaveStatus status = ex is JsonException or NotSupportedException
            ? SettingsSaveStatus.SerializationFailure
            : ex is IOException or UnauthorizedAccessException || ex is SqliteException { SqliteErrorCode: 5 or 6 or 8 or 10 or 13 or 14 }
                ? SettingsSaveStatus.IoFailure
                : SettingsSaveStatus.UnknownFailure;
        return new SettingsSaveResult(status, _dbPath, "設定を保存できませんでした。", ex.Message);
    }

    private static SettingsLoadStatus ClassifyLoadFailure(Exception ex)
    {
        if (ex is SettingsVersionException) return SettingsLoadStatus.UnsupportedVersion;
        if (ex is SettingsStructureException) return SettingsLoadStatus.Corrupt;
        if (ex is JsonException) return SettingsLoadStatus.Corrupt;
        if (ex is IOException or UnauthorizedAccessException) return SettingsLoadStatus.IoFailure;
        if (ex is SqliteException sqliteException)
        {
            return sqliteException.SqliteErrorCode is 5 or 6 or 8 or 10 or 13 or 14 ? SettingsLoadStatus.IoFailure : sqliteException.SqliteErrorCode is 11 or 26 ? SettingsLoadStatus.Corrupt : SettingsLoadStatus.UnknownFailure;
        }

        return SettingsLoadStatus.UnknownFailure;
    }

    private sealed class SettingsVersionException : Exception { public SettingsVersionException(string message) : base(message) { } }
    private sealed class SettingsStructureException : Exception { public SettingsStructureException(string message) : base(message) { } }
    public enum SettingsLoadStatus { Success, NotFound, RecoveredFromBackup, PayloadVersionMismatch, UnsupportedVersion, Corrupt, IoFailure, UnknownFailure }
    public enum SettingsPayloadVersionStatus { Unknown, Current, MigrationAvailable, UnsupportedOlder, UnsupportedFuture }
    public readonly record struct PayloadVersionDecision(SettingsPayloadVersionStatus Status, bool IsSupported);
    public sealed record SettingsLoadResult(
        AppSettings Settings,
        SettingsManager.SettingsLoadMetadata Metadata,
        SettingsLoadStatus Status,
        bool CanWritePrimary,
        bool RecoveredFromBackup = false,
        int? PayloadVersion = null,
        int SupportedPayloadVersion = CurrentPayloadVersion,
        SettingsPayloadVersionStatus PayloadStatus = SettingsPayloadVersionStatus.Unknown,
        bool PrimaryPayloadProtected = false,
        int? ProtectedPrimaryPayloadVersion = null,
        SettingsPayloadVersionStatus ProtectedPrimaryPayloadStatus = SettingsPayloadVersionStatus.Unknown);
    public enum SettingsSaveStatus { Success, PrimarySavedBackupFailed, PrimarySavedBackupRotationFailed, SerializationFailure, IoFailure, PayloadReplacementConfirmationRequired, SuppressedByPayloadProtection, UnknownFailure }
    private enum BackupGenerationStatus { Success, SnapshotFailed, RotationFailed }
    public sealed record SettingsSaveResult(SettingsSaveStatus Status, string TargetPath, string UserMessage, string? DiagnosticDetail, bool BackupSucceeded = false)
    {
        public bool Succeeded => Status is SettingsSaveStatus.Success or SettingsSaveStatus.PrimarySavedBackupFailed or SettingsSaveStatus.PrimarySavedBackupRotationFailed;
        public bool PrimarySaved => Succeeded;
        public bool SuppressedByPayloadProtection => Status == SettingsSaveStatus.SuppressedByPayloadProtection;
    }
    public sealed record SettingsTransferResult(
        bool Succeeded,
        string UserMessage,
        string? DiagnosticDetail,
        AppSettings? Settings,
        bool BackupSucceeded = true,
        int? PayloadVersion = null,
        int SupportedPayloadVersion = CurrentPayloadVersion,
        SettingsPayloadVersionStatus PayloadStatus = SettingsPayloadVersionStatus.Unknown);
    private sealed class SettingsTransferDocument
    {
        public int FormatVersion { get; set; }
        public int PayloadVersion { get; set; }
        public JsonElement Settings { get; set; }
    }

    private static PayloadVersionDecision EvaluatePayloadVersion(int payloadVersion)
    {
        if (payloadVersion == CurrentPayloadVersion)
        {
            return new PayloadVersionDecision(SettingsPayloadVersionStatus.Current, true);
        }

        return payloadVersion < CurrentPayloadVersion
            ? new PayloadVersionDecision(SettingsPayloadVersionStatus.UnsupportedOlder, false)
            : new PayloadVersionDecision(SettingsPayloadVersionStatus.UnsupportedFuture, false);
    }
}
