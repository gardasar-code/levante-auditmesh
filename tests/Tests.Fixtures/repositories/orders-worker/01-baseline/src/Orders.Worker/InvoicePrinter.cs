using Orders.Contracts;

namespace Orders.Worker;

public static class InvoicePrinter
{
    public static string Print(OrderDto order) => $"{order.CustomerName.PadRight(20)}{order.Total,10:0.00}";
}
