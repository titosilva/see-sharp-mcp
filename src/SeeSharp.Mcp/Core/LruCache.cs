namespace SeeSharp.Mcp.Core;

public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private readonly int _capacity;
    private readonly Action<TValue>? _onEvict;
    private readonly LinkedList<TKey> _order = new();
    private readonly Dictionary<TKey, (TValue Value, LinkedListNode<TKey> Node)> _map;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LruCache(int capacity, Action<TValue>? onEvict = null)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
        _onEvict = onEvict;
        _map = new Dictionary<TKey, (TValue, LinkedListNode<TKey>)>(capacity);
    }

    public bool TryGet(TKey key, out TValue? value)
    {
        _lock.Wait();
        try
        {
            if (_map.TryGetValue(key, out var entry))
            {
                _order.Remove(entry.Node);
                _order.AddFirst(entry.Node);
                value = entry.Value;
                return true;
            }
            value = default;
            return false;
        }
        finally { _lock.Release(); }
    }

    public void Put(TKey key, TValue value)
    {
        _lock.Wait();
        try
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _order.Remove(existing.Node);
                _map.Remove(key);
            }

            if (_map.Count >= _capacity)
            {
                var lruKey = _order.Last!.Value;
                _order.RemoveLast();
                if (_map.Remove(lruKey, out var evicted))
                    _onEvict?.Invoke(evicted.Value);
            }

            var node = _order.AddFirst(key);
            _map[key] = (value, node);
        }
        finally { _lock.Release(); }
    }

    public bool Remove(TKey key)
    {
        _lock.Wait();
        try
        {
            if (_map.Remove(key, out var entry))
            {
                _order.Remove(entry.Node);
                _onEvict?.Invoke(entry.Value);
                return true;
            }
            return false;
        }
        finally { _lock.Release(); }
    }

    public IReadOnlyList<TKey> Keys
    {
        get
        {
            _lock.Wait();
            try { return _order.ToList(); }
            finally { _lock.Release(); }
        }
    }
}
