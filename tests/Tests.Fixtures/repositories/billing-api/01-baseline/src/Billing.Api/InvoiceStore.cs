namespace Billing.Api;

public sealed class InvoiceStore
{
    private readonly Dictionary<int, InvoiceDto> _invoices = new()
    {
        [1] = new InvoiceDto { Id = 1, Customer = "ada", PayableOn = new DateOnly(2026, 2, 1), Total = 120m, Note = "First order" },
        [2] = new InvoiceDto { Id = 2, Customer = "joan", PayableOn = new DateOnly(2026, 2, 3), Total = 80m, Note = "Thank you" },
    };

    public InvoiceDto? Find(int id, string customer)
    {
        var invoice = _invoices.GetValueOrDefault(id);
        return invoice;
    }
}
