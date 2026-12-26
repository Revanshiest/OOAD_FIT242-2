using System.Collections.Immutable;
using GameServer.Messaging;

namespace GameServer.Endpoint;

public sealed class CompositeAuthenticator : IAuthenticator, IMessageAuthentication
{
    private readonly ImmutableArray<Func<InboundMessage, InboundMessage?>> _authenticators;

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

        _authenticators = materialized.Select(MessageAuthentication.Bind).ToImmutableArray();
    }

    public bool TryAuthenticate(InboundMessage message) => Authenticate(message) is not null;

    public InboundMessage? Authenticate(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return _authenticators.Select(authenticate => authenticate(message)).FirstOrDefault(result => result is not null);
    }
}
