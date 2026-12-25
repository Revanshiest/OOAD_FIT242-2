using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public interface IAuthDomainEventHandler<in TEvent>
    where TEvent : IAuthDomainEvent
{
    void Handle(TEvent domainEvent);
}

public interface IAuthDomainEventPublisher
{
    void Publish<TEvent>(TEvent domainEvent)
        where TEvent : IAuthDomainEvent;
}
