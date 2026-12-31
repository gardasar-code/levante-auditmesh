namespace Billing.Api;

public sealed class RefundReceiver
{
    private readonly Lock _gate = new();
    private readonly HashSet<Guid> _received = [];

    public decimal Refunded { get; private set; }

    public void Receive(MoneyMessage message)
    {
        lock (_gate)
        {
            if (_received.Add(message.MessageId))
            {
                Refunded += message.Amount;
            }
        }
    }
}
