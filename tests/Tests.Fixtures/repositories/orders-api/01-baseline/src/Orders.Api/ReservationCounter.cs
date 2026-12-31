namespace Orders.Api;

public sealed class ReservationCounter
{
    private readonly Lock _gate = new();
    private int _free = 1;

    public bool TryReserve()
    {
        lock (_gate)
        {
            var current = _free;
            if (current == 0)
            {
                return false;
            }

            _free = current - 1;
            return true;
        }
    }
}
