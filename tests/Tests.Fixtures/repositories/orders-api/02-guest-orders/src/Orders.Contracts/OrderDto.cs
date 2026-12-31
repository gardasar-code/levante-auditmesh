namespace Orders.Contracts;

public sealed record OrderDto
{
    public required int Id { get; init; }

    /// <summary>Null for an order without an account.</summary>
    public required string? CustomerName { get; init; }

    public required decimal Total { get; init; }

    public string? Note { get; init; }
}
