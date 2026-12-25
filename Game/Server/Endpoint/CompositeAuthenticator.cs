using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Messaging;

namespace GameServer.Endpoint;

public sealed class CompositeAuthenticator : IAuthenticator, IPlayerIdentityResolver
{
    private readonly ImmutableArray<IAuthenticator> _authenticators;

    public CompositeAuthenticator(IEnumerable<IAuthenticator> authenticators)
    {
        ArgumentNullException.ThrowIfNull(authenticators);

        ImmutableArray<IAuthenticator> materialized = authenticators.ToImmutableArray();
        if (materialized.IsEmpty)
        {
            throw new ArgumentException("At least one authenticator must be provided.", nameof(authenticators));
        }

        if (materialized.Any(authenticator => authenticator is null))
        {
            throw new ArgumentException("Authenticators must not contain null entries.", nameof(authenticators));
        }

        _authenticators = materialized;
    }

    public bool TryAuthenticate(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return _authenticators.Any(authenticator => authenticator.TryAuthenticate(message));
    }

    public Option<PlayerId> ResolvePlayerId(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return _authenticators
            .OfType<IPlayerIdentityResolver>()
            .Select(resolver => resolver.ResolvePlayerId(message))
            .FirstOrDefault(playerId => playerId.IsSome);
    }
}
