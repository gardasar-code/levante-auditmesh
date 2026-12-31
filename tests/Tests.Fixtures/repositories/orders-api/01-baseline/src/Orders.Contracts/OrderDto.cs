namespace Orders.Contracts;

public sealed record OrderDto
{
    public required int Id { get; init; }

    public required string CustomerName { get; init; }

    public required decimal Total { get; init; }
}
