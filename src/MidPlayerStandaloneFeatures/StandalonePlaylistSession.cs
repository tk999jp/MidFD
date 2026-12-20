namespace MidFD.Standalone;

internal sealed class StandalonePlaylistSession
{
    private readonly List<StandaloneMediaItem> _items = [];
    private int _currentIndex = -1;
    private long _generation;
    private long _playlistGeneration;

    public IReadOnlyList<StandaloneMediaItem> Items => _items;
    public int CurrentIndex => _currentIndex;
    public long Generation => _generation;
    public long PlaylistGeneration => _playlistGeneration;
    public StandaloneMediaItem? Current => _currentIndex >= 0 && _currentIndex < _items.Count
        ? _items[_currentIndex]
        : null;

    public int Add(IEnumerable<StandaloneMediaItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        int previousCount = _items.Count;
        _items.AddRange(items);
        if (_items.Count != previousCount) _playlistGeneration++;
        if (_currentIndex < 0 && _items.Count > 0)
        {
            _currentIndex = 0;
            _generation++;
        }
        return _items.Count - previousCount;
    }

    public void Replace(IReadOnlyList<StandaloneMediaItem> items, int selectedIndex)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Any(item => item is null))
            throw new ArgumentException("Playlist項目にnullは指定できません。", nameof(items));
        if (items.Count == 0 ? selectedIndex != -1 : selectedIndex < 0 || selectedIndex >= items.Count)
            throw new ArgumentOutOfRangeException(nameof(selectedIndex), "選択indexがPlaylist項目の範囲外です。");

        _items.Clear();
        _items.AddRange(items);
        _currentIndex = selectedIndex;
        _generation++;
        _playlistGeneration++;
    }

    public StandaloneMediaItem? Select(int index)
    {
        if (index < 0 || index >= _items.Count) return null;
        if (_currentIndex != index)
        {
            _currentIndex = index;
            _generation++;
        }
        return _items[index];
    }

    public StandaloneMediaItem? Next()
        => Select(_currentIndex + 1);

    public StandaloneMediaItem? Previous()
        => Select(_currentIndex - 1);

    public StandaloneMediaItem? AdvanceAfterNaturalEnd(long expectedGeneration)
    {
        if (expectedGeneration != _generation || _currentIndex < 0) return null;
        return Next();
    }

    public bool Move(int index, int destinationIndex)
    {
        if (index < 0 || index >= _items.Count || destinationIndex < 0 || destinationIndex >= _items.Count)
            return false;
        if (index == destinationIndex) return true;

        StandaloneMediaItem item = _items[index];
        int currentIndex = _currentIndex;
        _items.RemoveAt(index);
        _items.Insert(destinationIndex, item);
        if (index == currentIndex) _currentIndex = destinationIndex;
        else if (index < currentIndex && destinationIndex >= currentIndex) _currentIndex--;
        else if (index > currentIndex && destinationIndex <= currentIndex) _currentIndex++;
        _playlistGeneration++;
        return true;
    }

    public StandaloneMediaItem? RemoveAt(int index)
    {
        if (index < 0 || index >= _items.Count) return null;
        bool removingCurrent = index == _currentIndex;
        _items.RemoveAt(index);
        _playlistGeneration++;
        if (_items.Count == 0)
        {
            _currentIndex = -1;
            _generation++;
            return null;
        }

        if (removingCurrent)
        {
            _currentIndex = Math.Min(index, _items.Count - 1);
            _generation++;
            return Current;
        }
        if (index < _currentIndex) _currentIndex--;
        return null;
    }

    public void Clear()
    {
        if (_items.Count == 0) return;
        _items.Clear();
        _currentIndex = -1;
        _generation++;
        _playlistGeneration++;
    }
}
