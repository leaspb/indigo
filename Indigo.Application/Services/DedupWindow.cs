using System.Collections.Generic;
using Indigo.Domain.Models;

namespace Indigo.Application.Services;

public sealed class DedupWindow
{
    private readonly int _capacity;
    private readonly Queue<string> _order = new();
    private readonly HashSet<string> _entries = new(StringComparer.Ordinal);

    public DedupWindow(int capacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Dedup window capacity must be positive.");
        }

        _capacity = capacity;
    }

    public bool IsDuplicate(NormalizedTick tick)
    {
        ArgumentNullException.ThrowIfNull(tick);

        var key = BuildKey(tick);
        if (_entries.Contains(key))
        {
            return true;
        }

        _entries.Add(key);
        _order.Enqueue(key);

        if (_order.Count > _capacity)
        {
            var evicted = _order.Dequeue();
            _entries.Remove(evicted);
        }

        return false;
    }

    internal static string BuildKey(NormalizedTick tick)
    {
        return string.Join(
            '|',
            tick.Source,
            tick.Ticker,
            tick.Price.ToString(System.Globalization.CultureInfo.InvariantCulture),
            tick.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture),
            tick.ExchangeTimestamp.ToUnixTimeMilliseconds());
    }
}
