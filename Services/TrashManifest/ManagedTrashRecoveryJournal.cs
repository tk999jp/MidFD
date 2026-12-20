using System.Text.Json;
using MidFD.Services;

namespace MidFD.Services.TrashManifestStore;

internal enum ManagedTrashRecoveryState
{
    PendingMove,
    Moved,
    Conflict,
    Unknown
}

internal sealed class ManagedTrashRecoveryRecord
{
    public string AttemptId { get; set; } = string.Empty;
    public string BatchId { get; set; } = string.Empty;
    public string ItemId { get; set; } = string.Empty;
    public string OriginalPath { get; set; } = string.Empty;
    public string TrashPath { get; set; } = string.Empty;
    public string OriginalName { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public VerifiedObjectStamp? ExpectedObject { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public ManagedTrashRecoveryState State { get; set; } = ManagedTrashRecoveryState.PendingMove;
    public string? LastError { get; set; }
    public long JournalEpoch { get; set; }
}

internal sealed class ManagedTrashRecoveryJournalPayload
{
    public long JournalEpoch { get; set; }
    public List<ManagedTrashRecoveryRecord> Records { get; set; } = new();
}

internal enum ManagedTrashRegistrationOutcome
{
    Registered,
    RolledBack,
    RecoveryPending
}

internal sealed record ManagedTrashRegistrationItemResult(
    TrashManifestRecord Record,
    ManagedTrashRegistrationOutcome Outcome,
    string? ErrorMessage = null);

internal sealed record ManagedTrashRegistrationResult(
    IReadOnlyList<ManagedTrashRegistrationItemResult> Items,
    Exception? RegistrationException = null)
{
    public int RegisteredCount => Items.Count(i => i.Outcome == ManagedTrashRegistrationOutcome.Registered);
    public int RolledBackCount => Items.Count(i => i.Outcome == ManagedTrashRegistrationOutcome.RolledBack);
    public int RecoveryPendingCount => Items.Count(i => i.Outcome == ManagedTrashRegistrationOutcome.RecoveryPending);
    public bool HasNonRegistered => Items.Any(i => i.Outcome != ManagedTrashRegistrationOutcome.Registered);
}

internal sealed class ManagedTrashRecoveryJournal
{
    private readonly string _journalPath;
    private readonly string _pendingAppendPath;
    private readonly JsonSerializerOptions _jsonOptions;
    private long _currentEpoch;
    private bool _epochLoaded;
    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    public ManagedTrashRecoveryJournal(string journalPath, JsonSerializerOptions jsonOptions)
    {
        _journalPath = Path.GetFullPath(journalPath);
        _pendingAppendPath = _journalPath + ".pending.jsonl";
        _jsonOptions = jsonOptions;
    }

    public string JournalPath => _journalPath;

    public List<ManagedTrashRecoveryRecord> Load()
    {
        ManagedTrashRecoveryJournalPayload basePayload = LoadBaseJournalPayload();
        _currentEpoch = basePayload.JournalEpoch;
        _epochLoaded = true;

        List<ManagedTrashRecoveryRecord> appended = LoadPendingAppendLog(basePayload.JournalEpoch);
        if (appended.Count == 0)
        {
            return basePayload.Records;
        }

        var byAttempt = new Dictionary<string, ManagedTrashRecoveryRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (ManagedTrashRecoveryRecord rec in basePayload.Records)
        {
            if (!string.IsNullOrWhiteSpace(rec.AttemptId))
            {
                byAttempt[rec.AttemptId] = rec;
            }
        }
        foreach (ManagedTrashRecoveryRecord rec in appended)
        {
            if (!string.IsNullOrWhiteSpace(rec.AttemptId))
            {
                byAttempt[rec.AttemptId] = rec;
            }
        }
        return byAttempt.Values.ToList();
    }

    private ManagedTrashRecoveryJournalPayload LoadBaseJournalPayload()
    {
        try
        {
            using FileStream stream = File.Open(_journalPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            ManagedTrashRecoveryJournalPayload? payload = JsonSerializer.Deserialize<ManagedTrashRecoveryJournalPayload>(stream, _jsonOptions);
            if (payload?.Records == null)
            {
                throw new JsonException("Managed trash recovery journal payload is invalid.");
            }
            return payload;
        }
        catch (FileNotFoundException)
        {
            return new ManagedTrashRecoveryJournalPayload();
        }
        catch (DirectoryNotFoundException)
        {
            return new ManagedTrashRecoveryJournalPayload();
        }
    }

    private List<ManagedTrashRecoveryRecord> LoadPendingAppendLog(long expectedEpoch)
    {
        var result = new List<ManagedTrashRecoveryRecord>();
        try
        {
            using FileStream stream = File.Open(_pendingAppendPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line;
            int lineNumber = 0;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line)) continue;
                ManagedTrashRecoveryRecord? rec;
                try
                {
                    rec = JsonSerializer.Deserialize<ManagedTrashRecoveryRecord>(line, _jsonOptions);
                }
                catch (JsonException ex)
                {
                    // Skip torn/incomplete trailing append line without losing valid preceding recovery records.
                    LogService.Warn($"[MidFdTrash] Ignored malformed recovery journal append line {lineNumber}: {ex.Message}");
                    continue;
                }
                if (rec == null)
                {
                    continue;
                }
                if (rec.JournalEpoch != expectedEpoch)
                {
                    // Ignore stale append lines from an earlier epoch if the pending file could not be deleted after Save().
                    continue;
                }
                result.Add(rec);
            }
        }
        catch (FileNotFoundException)
        {
            // No pending append entries.
        }
        catch (DirectoryNotFoundException)
        {
            // No pending append entries.
        }
        return result;
    }

    public void AppendPending(ManagedTrashRecoveryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!_epochLoaded)
        {
            _currentEpoch = LoadBaseJournalPayload().JournalEpoch;
            _epochLoaded = true;
        }
        record.JournalEpoch = _currentEpoch;

        string? directory = Path.GetDirectoryName(_pendingAppendPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string line = "\n" + JsonSerializer.Serialize(record, CompactJsonOptions) + "\n";
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(line);
        using var stream = new FileStream(_pendingAppendPath, FileMode.Append, FileAccess.Write, FileShare.Read);
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }

    public void Save(IReadOnlyList<ManagedTrashRecoveryRecord> records)
    {
        string? directory = Path.GetDirectoryName(_journalPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        long baseEpoch = 0;
        try
        {
            baseEpoch = LoadBaseJournalPayload().JournalEpoch;
        }
        catch
        {
            // Keep monotonic advance even if existing base payload cannot be read here.
        }
        long nextEpoch = Math.Max(_currentEpoch, baseEpoch) + 1;
        var payload = new ManagedTrashRecoveryJournalPayload
        {
            JournalEpoch = nextEpoch,
            Records = records.Select(r =>
            {
                r.JournalEpoch = nextEpoch;
                return r;
            }).ToList()
        };
        AtomicFileWriter.Write(_journalPath, stream => JsonSerializer.Serialize(stream, payload, CompactJsonOptions));
        _currentEpoch = nextEpoch;
        _epochLoaded = true;
        TryDeletePendingAppendLog();
    }

    private void TryDeletePendingAppendLog()
    {
        try
        {
            if (File.Exists(_pendingAppendPath))
            {
                File.Delete(_pendingAppendPath);
            }
        }
        catch
        {
            // Ignore cleanup failure; Load() deduplicates by AttemptId.
        }
    }

    public void RemoveBatch(ISet<string> attemptIds, ISet<string> trashPaths)
    {
        if (attemptIds.Count == 0 && trashPaths.Count == 0)
        {
            return;
        }

        List<ManagedTrashRecoveryRecord> records = Load();
        int removed = records.RemoveAll(r =>
            (!string.IsNullOrWhiteSpace(r.AttemptId) && attemptIds.Contains(r.AttemptId)) ||
            (!string.IsNullOrWhiteSpace(r.TrashPath) && trashPaths.Contains(r.TrashPath)));
        if (removed > 0)
        {
            Save(records);
        }
    }

    public void Upsert(ManagedTrashRecoveryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        List<ManagedTrashRecoveryRecord> records = Load();
        records.RemoveAll(r => string.Equals(r.AttemptId, record.AttemptId, StringComparison.OrdinalIgnoreCase));
        records.Add(record);
        Save(records);
    }

    public void UpdateState(string attemptId, ManagedTrashRecoveryState state, string? error = null)
    {
        List<ManagedTrashRecoveryRecord> records = Load();
        ManagedTrashRecoveryRecord? existing = records.FirstOrDefault(r =>
            string.Equals(r.AttemptId, attemptId, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            return;
        }

        existing.State = state;
        existing.LastError = error;
        Save(records);
    }

    public void RemoveByAttemptId(string attemptId)
    {
        List<ManagedTrashRecoveryRecord> records = Load();
        int removed = records.RemoveAll(r => string.Equals(r.AttemptId, attemptId, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            Save(records);
        }
    }

    public void RemoveByTrashPath(string trashPath)
    {
        if (string.IsNullOrWhiteSpace(trashPath))
        {
            return;
        }

        List<ManagedTrashRecoveryRecord> records = Load();
        int removed = records.RemoveAll(r => string.Equals(r.TrashPath, trashPath, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            Save(records);
        }
    }
}
