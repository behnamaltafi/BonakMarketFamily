namespace BonakMarket.Messaging.Tasks;

internal sealed class MessagingReadiness
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void MarkReady() => _ready.TrySetResult();

    internal Task WaitAsync(CancellationToken cancellationToken) => _ready.Task.WaitAsync(cancellationToken);
}
