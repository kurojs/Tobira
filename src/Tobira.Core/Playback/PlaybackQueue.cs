namespace Tobira.Core.Playback;

/// <summary>One playable episode in the "Up next" queue.</summary>
public sealed record QueueItem
{
    public required string EpisodeId { get; init; }

    public required long CollectionId { get; init; }

    public required string Title { get; init; }

    public string? AudioUrl { get; init; }

    public string? ShowTitle { get; init; }

    public string? ArtworkUrl { get; init; }

    public TimeSpan? Duration { get; init; }
}

/// <summary>
/// "Up next" queue: ordered items, a movable current index and a
/// reorderable tail. Pure logic so it can be tested without audio hardware.
/// </summary>
public sealed class PlaybackQueue
{
    private readonly List<QueueItem> _items = new();
    private int _index = -1;

    public IReadOnlyList<QueueItem> Items => _items;

    public int CurrentIndex => _index;

    public QueueItem? Current => _index >= 0 && _index < _items.Count ? _items[_index] : null;

    public bool HasNext => _index >= 0 && _index < _items.Count - 1;

    public bool IsEmpty => _items.Count == 0;

    /// <summary>Replaces the queue and positions the cursor.</summary>
    public QueueItem? SetQueue(IEnumerable<QueueItem> items, int startIndex = 0)
    {
        _items.Clear();
        _items.AddRange(items);
        _index = _items.Count == 0 ? -1 : Math.Clamp(startIndex, 0, _items.Count - 1);
        return Current;
    }

    /// <summary>Appends an episode at the end (the explicit "A continuación" action).</summary>
    public void Enqueue(QueueItem item) => _items.Add(item);

    /// <summary>Inserts right after the current episode.</summary>
    public void PlayNext(QueueItem item)
    {
        var insertAt = _index < 0 ? 0 : _index + 1;
        _items.Insert(insertAt, item);
        if (_index < 0)
        {
            _index = 0;
        }
    }

    public QueueItem? MoveNext()
    {
        if (!HasNext)
        {
            return null;
        }

        _index++;
        return Current;
    }

    public QueueItem? PlayAt(int index)
    {
        if (index < 0 || index >= _items.Count)
        {
            return null;
        }

        _index = index;
        return Current;
    }

    /// <summary>Moves an item, keeping the current episode selected when it moves.</summary>
    public bool Move(int from, int to)
    {
        if (from < 0 || from >= _items.Count || to < 0 || to >= _items.Count || from == to)
        {
            return false;
        }

        var item = _items[from];
        _items.RemoveAt(from);
        _items.Insert(to, item);

        if (from == _index)
        {
            _index = to;
        }
        else if (from < _index && to >= _index)
        {
            _index--;
        }
        else if (from > _index && to <= _index)
        {
            _index++;
        }

        return true;
    }

    public bool Remove(string episodeId)
    {
        var index = _items.FindIndex(item => item.EpisodeId == episodeId);
        if (index < 0)
        {
            return false;
        }

        _items.RemoveAt(index);

        if (index < _index)
        {
            _index--;
        }
        else if (index == _index)
        {
            _index = Math.Min(_index, _items.Count - 1);
        }

        return true;
    }

    public void Clear()
    {
        _items.Clear();
        _index = -1;
    }
}
