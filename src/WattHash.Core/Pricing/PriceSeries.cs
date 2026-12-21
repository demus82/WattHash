namespace WattHash.Core.Pricing;

/// <summary>Spot prices by slot: key = slot start (UTC), value = c/kWh excluding VAT. Not thread-safe; share clones.</summary>
public sealed class PriceSeries
{
    private readonly SortedDictionary<DateTimeOffset, decimal> _slots = new();

    public PriceSeries(IEnumerable<KeyValuePair<DateTimeOffset, decimal>>? slots = null)
    {
        if (slots is null) return;
        foreach (var (start, spot) in slots) _slots[start.ToUniversalTime()] = spot;
    }

    public IReadOnlyDictionary<DateTimeOffset, decimal> Slots => _slots;

    public DateTimeOffset? LastSlotUtc => _slots.Count == 0 ? null : _slots.Keys.Last();

    public bool TryGetSpot(DateTimeOffset slotStartUtc, out decimal spotExVat) =>
        _slots.TryGetValue(slotStartUtc.ToUniversalTime(), out spotExVat);

    /// <summary>Adds the slots, overwriting any already present.</summary>
    public void Merge(IReadOnlyDictionary<DateTimeOffset, decimal> slots)
    {
        foreach (var (start, spot) in slots) _slots[start.ToUniversalTime()] = spot;
    }

    public bool IsDayComplete(DateOnly finnishDate) =>
        HasAll(FinnishTime.DayStartUtc(finnishDate), FinnishTime.DayStartUtc(finnishDate.AddDays(1)));

    /// <summary>Every slot from the current one to the end of today (Finnish time) is present.</summary>
    public bool CoversRestOfDay(DateTimeOffset nowUtc) =>
        HasAll(Slot.Floor(nowUtc), FinnishTime.DayStartUtc(FinnishTime.LocalDate(nowUtc).AddDays(1)));

    public void PruneBefore(DateTimeOffset utc)
    {
        foreach (var key in _slots.Keys.TakeWhile(k => k < utc).ToList()) _slots.Remove(key);
    }

    public PriceSeries Clone() => new(_slots);

    private bool HasAll(DateTimeOffset fromUtc, DateTimeOffset toUtc)
    {
        for (var t = fromUtc; t < toUtc; t += Slot.Length)
        {
            if (!_slots.ContainsKey(t)) return false;
        }
        return true;
    }
}
