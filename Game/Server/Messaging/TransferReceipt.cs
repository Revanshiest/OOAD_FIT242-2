namespace GameServer.Messaging;

internal sealed class TransferReceipt
{
    private ReceiptResult? _result;

    public bool IsAccepted => Volatile.Read(ref _result)?.Accepted is true;

    public bool IsRejected => Volatile.Read(ref _result)?.Accepted is false;

    public void Complete(bool accepted) =>
        Interlocked.CompareExchange(ref _result, new ReceiptResult(accepted), null);

    private sealed record ReceiptResult(bool Accepted);
}
