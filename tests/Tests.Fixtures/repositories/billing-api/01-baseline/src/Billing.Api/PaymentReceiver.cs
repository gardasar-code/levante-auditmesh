namespace Billing.Api;

public sealed record MoneyMessage(Guid MessageId, decimal Amount);

public sealed class PaymentReceiver
{
    private readonly Lock _gate = new();

    public decimal Balance { get; private set; }

    public void Receive(MoneyMessage message)
    {
        lock (_gate)
        {
            Balance += message.Amount;
        }
    }
}
