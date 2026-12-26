namespace Widget.Services;

/// <summary>Urutan putar. Setelah yang terakhir, kembali ke yang pertama.</summary>
internal sealed class PlayQueue<T> where T : class
{
    private IReadOnlyList<T> _items = [];
    private List<T> _order = [];
    private int _at;
    private bool _shuffle;

    public int Count => _order.Count;

    public T? Current => _order.Count > 0 ? _order[_at] : null;

    /// <summary>Urutan acak. Bisa diganti di tengah jalan tanpa mengganti yang sedang diputar.</summary>
    public bool Shuffle
    {
        get => _shuffle;
        set
        {
            if (value == _shuffle) return;
            _shuffle = value;
            if (Current is { } current) Arrange(current);
        }
    }

    public void Start(IReadOnlyList<T> items, T first)
    {
        _items = items;
        Arrange(first);
    }

    public T? Move(int step)
    {
        if (_order.Count == 0) return null;
        _at = ((_at + step) % _order.Count + _order.Count) % _order.Count;
        return Current;
    }

    public void Clear()
    {
        _items = [];
        _order = [];
        _at = 0;
    }

    private void Arrange(T first)
    {
        if (_shuffle)
        {
            var others = _items.Where(item => item != first).ToArray();
            Random.Shared.Shuffle(others);
            _order = [first, .. others];
        }
        else
        {
            _order = [.. _items];
        }
        _at = _order.IndexOf(first);
    }
}
