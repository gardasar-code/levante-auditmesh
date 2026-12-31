namespace Billing.Api;

public sealed record Receipt(int Id, string Customer, decimal Paid);

public sealed class ReceiptStore
{
    private readonly Dictionary<int, Receipt> _receipts = new()
    {
        [1] = new Receipt(1, "ada", 120m),
        [2] = new Receipt(2, "joan", 80m),
    };

    public Receipt? Find(int id, string customer)
    {
        var receipt = _receipts.GetValueOrDefault(id);
        return receipt?.Customer == customer ? receipt : null;
    }
}
