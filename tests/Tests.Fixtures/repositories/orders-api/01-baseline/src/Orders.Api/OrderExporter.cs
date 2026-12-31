namespace Orders.Api;

public sealed class OrderExporter(OrderStore store)
{
    private static readonly TimeSpan PauseBetweenPages = TimeSpan.FromMilliseconds(200);

    public async Task<string> ExportAsync(CancellationToken ct)
    {
        var lines = new List<string>();
        foreach (var order in store.All)
        {
            await Task.Delay(PauseBetweenPages);
            lines.Add($"{order.Id};{order.Total}");
        }

        return string.Join('\n', lines);
    }
}
