using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed class AuthDomainEventBus : IAuthDomainEventPublisher
{
    private readonly ImmutableDictionary<Type, ImmutableArray<Action<IAuthDomainEvent>>> _handlersByEventType;

    public AuthDomainEventBus()
        : this(ImmutableDictionary<Type, ImmutableArray<Action<IAuthDomainEvent>>>.Empty)
    {
    }

    private AuthDomainEventBus(
        ImmutableDictionary<Type, ImmutableArray<Action<IAuthDomainEvent>>> handlersByEventType)
    {
        _handlersByEventType = handlersByEventType;
    }

    public AuthDomainEventBus Subscribe<TEvent>(IAuthDomainEventHandler<TEvent> handler)
        where TEvent : IAuthDomainEvent
    {
        ArgumentNullException.ThrowIfNull(handler);

        Action<IAuthDomainEvent> typedDispatch = domainEvent => handler.Handle((TEvent)domainEvent);
        ImmutableArray<Action<IAuthDomainEvent>> existingHandlers = _handlersByEventType.TryGetValue(
            typeof(TEvent),
            out ImmutableArray<Action<IAuthDomainEvent>> registeredHandlers)
                ? registeredHandlers
                : ImmutableArray<Action<IAuthDomainEvent>>.Empty;

        return new AuthDomainEventBus(
            _handlersByEventType.SetItem(typeof(TEvent), existingHandlers.Add(typedDispatch)));
    }

    public void Publish<TEvent>(TEvent domainEvent)
        where TEvent : IAuthDomainEvent
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        ImmutableArray<Action<IAuthDomainEvent>> registeredHandlers = _handlersByEventType.TryGetValue(
            typeof(TEvent),
            out ImmutableArray<Action<IAuthDomainEvent>> handlers)
                ? handlers
                : ImmutableArray<Action<IAuthDomainEvent>>.Empty;

        _ = registeredHandlers.Aggregate(
            domainEvent,
            (currentEvent, handler) =>
            {
                handler(currentEvent);
                return currentEvent;
            });
    }
}
