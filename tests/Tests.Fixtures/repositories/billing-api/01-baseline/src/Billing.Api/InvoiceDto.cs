namespace Billing.Api;

public sealed record InvoiceDto
{
    public required int Id { get; init; }

    public required string Customer { get; init; }

    public required DateOnly PayableOn { get; init; }

    public required decimal Total { get; init; }

    public required string Note { get; init; }
}
