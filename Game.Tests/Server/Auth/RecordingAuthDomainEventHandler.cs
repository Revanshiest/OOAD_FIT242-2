using System.Collections.Concurrent;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace Game.Tests.Server.Auth;

public sealed class RecordingAuthDomainEventHandler<TEvent> : IAuthDomainEventHandler<TEvent>
    where TEvent : IAuthDomainEvent
{
    private readonly ConcurrentQueue<TEvent> _events = new();

    public IReadOnlyList<TEvent> Events => _events.ToArray();

    public void Handle(TEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        _events.Enqueue(domainEvent);
    }
}
