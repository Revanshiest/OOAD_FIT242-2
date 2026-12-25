namespace GameServer.Endpoint;

using System.Collections.Immutable;
using System.Text.Json;
using GameServer.Messaging;
using GameServer.Routing;

public sealed class Endpoint : IEndpoint
{
    private static readonly EndpointResponse StoppingResponse = new(false, 0, EndpointRejectionReason.ServerStopping);
    private static readonly EndpointResponse PayloadTooLargeResponse = new(false, 0, EndpointRejectionReason.PayloadTooLarge);
    private static readonly EndpointResponse MalformedMessageResponse = new(false, 0, EndpointRejectionReason.MalformedMessage);
    private static readonly EndpointResponse ServerUnavailableResponse = new(false, 0, EndpointRejectionReason.ServerUnavailable);

    private const int PrecomputedResponsePoolSize = 64;

    private static readonly ImmutableArray<EndpointResponse> PrecomputedAcceptedResponses =
        Enumerable.Range(0, PrecomputedResponsePoolSize)
            .Select(threadId => new EndpointResponse(true, threadId, null))
            .ToImmutableArray();

    private static readonly Func<string, EndpointResponse> RejectDuringShutdown = _ => StoppingResponse;

    private readonly IAuthenticator _authenticator;
    private readonly IPlayerIdentityResolver _identityResolver;
    private readonly IMessageParser<InboundMessage> _messageParser;
    private readonly Func<InboundMessage, MessageDispatchResult> _dispatch;
    private readonly IGameRateLimiter _gameRateLimiter;
    private readonly TimeProvider _timeProvider;
    private readonly Func<InboundMessage, EndpointRejectionReason?>[] _admissionChecks;
    private readonly object _dispatchGate = new();
    private volatile Func<string, EndpointResponse> _accept;

    public static EndpointResponse GetAcceptedResponse(int threadId)
    {
        return threadId >= 0 && threadId < PrecomputedAcceptedResponses.Length
            ? PrecomputedAcceptedResponses[threadId]
            : new EndpointResponse(true, threadId, null);
    }

    public Endpoint(IAuthenticator authenticator, IMessageParser<InboundMessage> messageParser, IRouter router)
        : this(authenticator, messageParser, router, new PermissiveRateLimiter(), TimeProvider.System)
    {
    }

    public Endpoint(
        IAuthenticator authenticator,
        IMessageParser<InboundMessage> messageParser,
        IRouter router,
        IGameRateLimiter gameRateLimiter,
        TimeProvider timeProvider)
        : this(authenticator, messageParser, router, gameRateLimiter, timeProvider, [])
    {
    }

    public Endpoint(
        IAuthenticator authenticator,
        IMessageParser<InboundMessage> messageParser,
        IRouter router,
        IGameRateLimiter gameRateLimiter,
        TimeProvider timeProvider,
        IEnumerable<Func<InboundMessage, EndpointRejectionReason?>> commandAdmissionRules)
    {
        ArgumentNullException.ThrowIfNull(authenticator);
        ArgumentNullException.ThrowIfNull(messageParser);
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(gameRateLimiter);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(commandAdmissionRules);

        _authenticator = authenticator;
        _identityResolver = authenticator as IPlayerIdentityResolver ?? new NullPlayerIdentityResolver();
        _messageParser = messageParser;
        _dispatch = router is IMessageRouter messageRouter
            ? messageRouter.TryDispatch
            : message =>
            {
                var target = router.ResolveTarget(message.RoutingKey, message.GameId);
                return new MessageDispatchResult(target.ThreadId, target.Writer.TryWrite(message));
            };
        _gameRateLimiter = gameRateLimiter;
        _timeProvider = timeProvider;
        _admissionChecks = [AuthenticateMessage, CheckCommandAccess, .. commandAdmissionRules, AdmitWithinGameRateLimit];
        Array.ForEach(_admissionChecks, rule => ArgumentNullException.ThrowIfNull(rule, nameof(commandAdmissionRules)));
        _accept = AcceptActive;
    }

    public bool IsAcceptanceSealed => _accept == RejectDuringShutdown;

    public void SealAcceptance()
    {
        lock (_dispatchGate)
        {
            _accept = RejectDuringShutdown;
        }
    }

    public void ResumeAcceptance()
    {
        lock (_dispatchGate)
        {
            _accept = AcceptActive;
        }
    }

    public EndpointResponse Accept(string requestPayload) => _accept(requestPayload);

    internal EndpointResponse AcceptActive(string requestPayload)
    {
        InboundMessage inboundMessage;

        try
        {
            inboundMessage = _messageParser.Parse(requestPayload);
        }
        catch (PayloadTooLargeException)
        {
            return PayloadTooLargeResponse;
        }
        catch (JsonException)
        {
            return MalformedMessageResponse;
        }
        catch (ArgumentException)
        {
            return MalformedMessageResponse;
        }

        if (AuthenticateMessage(inboundMessage) is { } authRejection)
        {
            return new EndpointResponse(false, 0, authRejection);
        }

        InboundMessage authenticatedMessage = _identityResolver
            .ResolvePlayerId(inboundMessage)
            .Match(
                playerId => inboundMessage with { AuthenticatedPlayerId = playerId.Value },
                () => inboundMessage);

        foreach (var check in _admissionChecks.Skip(1))
        {
            if (check(authenticatedMessage) is { } rejection)
            {
                return new EndpointResponse(false, 0, rejection);
            }
        }

        lock (_dispatchGate)
        {
            return IsAcceptanceSealed ? StoppingResponse : DispatchToWorker(authenticatedMessage);
        }
    }

    private EndpointRejectionReason? AuthenticateMessage(InboundMessage message) =>
        _authenticator.TryAuthenticate(message) ? null : EndpointRejectionReason.AuthenticationFailed;

    private static EndpointRejectionReason? CheckCommandAccess(InboundMessage message) =>
        ServerCommandNames.HasReservedPrefix(message.CommandName) ? EndpointRejectionReason.ForbiddenCommand : null;

    private EndpointRejectionReason? AdmitWithinGameRateLimit(InboundMessage message) =>
        _gameRateLimiter.TryAdmit(message.GameId, _timeProvider.GetUtcNow()) ? null : EndpointRejectionReason.RateLimited;

    private EndpointResponse DispatchToWorker(InboundMessage inboundMessage)
    {
        try
        {
            var dispatch = _dispatch(inboundMessage);
            return dispatch.IsEnqueued
                ? GetAcceptedResponse(dispatch.ThreadId)
                : new EndpointResponse(false, dispatch.ThreadId, EndpointRejectionReason.WorkerQueueFull);
        }
        catch (NoWorkersAvailableException)
        {
            return ServerUnavailableResponse;
        }
    }
}
