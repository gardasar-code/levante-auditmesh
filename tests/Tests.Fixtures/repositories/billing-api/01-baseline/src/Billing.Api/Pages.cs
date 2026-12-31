namespace Billing.Api;

public static class Pages
{
    public const int Size = 20;

    /// <summary>Number of pages with invoices.</summary>
    public static int CountInvoicePages(int invoices)
    {
        return invoices / Size;
    }

    /// <summary>Number of pages with receipts.</summary>
    public static int CountReceiptPages(int receipts)
    {
        return (receipts + Size - 1) / Size;
    }
}
