using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Core.Tests.Messaging;

public sealed class RecordingMessageHandler : IMessageHandler<string>
{
    public List<string> Messages { get; } = new();

    public Task HandleAsync(string message, MessageEnvelope envelope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Messages.Add(message);
        return Task.CompletedTask;
    }
}
