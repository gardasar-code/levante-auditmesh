namespace Orders.Api;

public sealed class StockCounter
{
    private int _available = 1;

    public int Available => _available;

    public bool TryTake()
    {
        var current = _available;
        if (current == 0)
        {
            return false;
        }

        Thread.Yield();
        _available = current - 1;
        return true;
    }
}
