using Orders.Contracts;

namespace Orders.Api;

public sealed class OrderStore
{
    private readonly Dictionary<int, OrderDto> _orders = new()
    {
        [1] = new OrderDto { Id = 1, CustomerName = "Ada", Total = 42.50m },
        [2] = new OrderDto { Id = 2, CustomerName = null, Total = 10.00m },
    };

    public IReadOnlyCollection<OrderDto> All => _orders.Values;

    public OrderDto? Find(int id) => _orders.GetValueOrDefault(id);

    public async Task WarmUpAsync()
    {
        foreach (var _ in _orders.Values.Take(10))
        {
            await Task.Yield();
        }
    }
}
