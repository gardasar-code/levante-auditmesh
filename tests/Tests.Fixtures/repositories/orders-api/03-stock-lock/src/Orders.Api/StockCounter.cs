namespace Orders.Api;

/// <summary>Items that can still be sold.</summary>
public sealed class StockCounter
{
    private readonly Lock _gate = new();
    private int _available = 1;

    public int Available => Volatile.Read(ref _available);

    public bool TryTake()
    {
        lock (_gate)
        {
            if (_available == 0)
            {
                return false;
            }

            _available--;
            return true;
        }
    }
}
