namespace MidFD.Standalone;

/// <summary>Immutable playback sequence, separate from the editable playlist.</summary>
internal sealed class StandalonePlaybackQueue
{
    private readonly List<QueueEntry> _entries = [];
    private int _currentIndex = -1;
    private int _selectedIndex = -1;
    private long _generation;

    public IReadOnlyList<QueueEntry> Entries => _entries;
    public int CurrentIndex => _currentIndex;
    public int SelectedIndex => _selectedIndex;
    public long Generation => _generation;
    public QueueEntry? Current => _currentIndex >= 0 && _currentIndex < _entries.Count ? _entries[_currentIndex] : null;

    public void Replace(IEnumerable<QueueEntry> entries, int selectedIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(entries);
        QueueEntry[] snapshot = entries.ToArray();
        if (snapshot.Any(entry => entry is null)) throw new ArgumentException("再生queueにnullは指定できません。", nameof(entries));
        if (snapshot.Length == 0 ? selectedIndex != -1 : selectedIndex < 0 || selectedIndex >= snapshot.Length)
            throw new ArgumentOutOfRangeException(nameof(selectedIndex));
        _entries.Clear();
        _entries.AddRange(snapshot);
        _currentIndex = selectedIndex;
        _selectedIndex = selectedIndex;
        _generation++;
    }

    public QueueEntry? Select(int index)
    {
        if (index < 0 || index >= _entries.Count) return null;
        _selectedIndex = index;
        return _entries[index];
    }

    public QueueEntry? Start(int index)
    {
        if (index < 0 || index >= _entries.Count) return null;
        _selectedIndex = index;
        _currentIndex = index;
        _generation++;
        return Current;
    }

    public QueueEntry? AdvanceAfterNaturalEnd(long expectedGeneration)
    {
        if (expectedGeneration != _generation || Current is not { AdvanceAfterEnd: true }) return null;
        return Start(_currentIndex + 1);
    }

    public void MarkCurrentRemovedFromEditablePlaylist(Guid entryId)
    {
        if (Current is { Source: PlaybackQueueSource.EditablePlaylist } current && current.Item.EntryId == entryId)
            _entries[_currentIndex] = current with { AdvanceAfterEnd = false };
    }

    internal sealed record QueueEntry(StandaloneMediaItem Item, PlaybackQueueSource Source, bool AdvanceAfterEnd = true);
}

internal enum PlaybackQueueSource
{
    TransientOpen,
    EditablePlaylist
}
