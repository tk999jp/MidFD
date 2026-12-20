using System.Drawing;

namespace MidFD.Presentation;

internal readonly record struct SendToMenuIconCacheStatistics(
    long Hits,
    long Misses,
    long ExtractionAttempts,
    int EntryCount);

/// <summary>
/// Owns reusable SendTo source bitmaps. Callers receive independent menu-owned clones.
/// This cache is intentionally synchronous and UI-thread-owned.
/// </summary>
internal sealed class SendToMenuIconCache : IDisposable
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(5);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _timeProvider;
    private bool _disposed;
    private long _hits;
    private long _misses;
    private long _extractionAttempts;

    internal SendToMenuIconCache(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    internal SendToMenuIconCacheStatistics Statistics => new(
        _hits,
        _misses,
        _extractionAttempts,
        _entries.Count);

    internal Bitmap? GetMenuImage(
        string filePath,
        FileAttributes attributes,
        Func<Bitmap?> extractSourceBitmap)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(extractSourceBitmap);

        bool hasKey = TryGetKey(filePath, out string key);
        Fingerprint fingerprint = default;
        bool hasFingerprint = hasKey && TryGetFingerprint(key, attributes, out fingerprint);
        if (!hasFingerprint)
        {
            if (hasKey)
            {
                RemoveEntry(key);
            }

            _misses++;
            _extractionAttempts++;
            return extractSourceBitmap();
        }

        if (_entries.TryGetValue(key, out Entry? cached))
        {
            if (cached.Fingerprint == fingerprint && !IsExpired(cached))
            {
                try
                {
                    Bitmap clone = CloneBitmap(cached.SourceBitmap);
                    _hits++;
                    return clone;
                }
                catch (Exception)
                {
                    // A damaged GDI+ source must not make the SendTo action disappear.
                    // Drop the bad source and use one uncached extraction for this menu.
                    RemoveEntry(key);
                    _misses++;
                    _extractionAttempts++;
                    return extractSourceBitmap();
                }
            }

            RemoveEntry(key);
        }

        _misses++;
        _extractionAttempts++;
        Bitmap? sourceBitmap = extractSourceBitmap();
        if (sourceBitmap is null)
        {
            return null;
        }

        Bitmap menuClone;
        try
        {
            menuClone = CloneBitmap(sourceBitmap);
        }
        catch
        {
            sourceBitmap.Dispose();
            throw;
        }

        try
        {
            _entries[key] = new Entry(fingerprint, _timeProvider.GetTimestamp(), sourceBitmap);
            return menuClone;
        }
        catch
        {
            menuClone.Dispose();
            sourceBitmap.Dispose();
            throw;
        }
    }

    internal void RemoveExpiredEntries()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (string key in _entries.Keys.ToArray())
        {
            if (_entries.TryGetValue(key, out Entry? entry) && IsExpired(entry))
            {
                RemoveEntry(key);
            }
        }
    }

    internal void RetainEntriesForDisplayedFiles(IEnumerable<string> filePaths)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(filePaths);

        var retainedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string filePath in filePaths)
        {
            if (TryGetKey(filePath, out string key))
            {
                retainedKeys.Add(key);
            }
        }

        foreach (string key in _entries.Keys.ToArray())
        {
            if (!retainedKeys.Contains(key))
            {
                RemoveEntry(key);
            }
        }
    }

    internal void Clear()
    {
        if (_disposed)
        {
            return;
        }

        foreach (Entry entry in _entries.Values)
        {
            entry.SourceBitmap.Dispose();
        }
        _entries.Clear();
    }

    internal void ResetStatistics()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _hits = 0;
        _misses = 0;
        _extractionAttempts = 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Clear();
        _disposed = true;
    }

    private bool IsExpired(Entry entry) =>
        _timeProvider.GetElapsedTime(entry.CreatedTimestamp) >= CacheLifetime;

    private void RemoveEntry(string key)
    {
        if (_entries.Remove(key, out Entry? entry))
        {
            entry.SourceBitmap.Dispose();
        }
    }

    private static Bitmap CloneBitmap(Bitmap source) => (Bitmap)source.Clone();

    private static bool TryGetKey(string path, out string key)
    {
        try
        {
            key = Path.GetFullPath(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            key = string.Empty;
            return false;
        }
    }

    private static bool TryGetFingerprint(string fullPath, FileAttributes attributes, out Fingerprint fingerprint)
    {
        if (attributes.HasFlag(FileAttributes.Directory) || attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            fingerprint = default;
            return false;
        }

        try
        {
            var fileInfo = new FileInfo(fullPath);
            fileInfo.Refresh();
            if (!fileInfo.Exists)
            {
                fingerprint = default;
                return false;
            }

            fingerprint = new Fingerprint(fileInfo.LastWriteTimeUtc, fileInfo.Length, attributes);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            fingerprint = default;
            return false;
        }
    }

    private readonly record struct Fingerprint(DateTime LastWriteTimeUtc, long Length, FileAttributes Attributes);

    private sealed record Entry(Fingerprint Fingerprint, long CreatedTimestamp, Bitmap SourceBitmap);
}
