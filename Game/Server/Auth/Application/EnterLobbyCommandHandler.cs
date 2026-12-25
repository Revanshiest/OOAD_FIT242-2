using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed record LobbyAdmissionResult(IssuedPlayerSession Session, LobbyEntry LobbyEntry);

public sealed class EnterLobbyCommandHandler(
    IPlayerSessionRepository sessionRepository,
    ILobbyEntryRepository lobbyEntryRepository,
    ISecureSecretGenerator secretGenerator,
    ISecretHasher secretHasher,
    IAuthDomainEventPublisher eventPublisher,
    AuthConfiguration configuration)
{
    private readonly IPlayerSessionRepository _sessionRepository =
        sessionRepository ?? throw new ArgumentNullException(nameof(sessionRepository));
    private readonly ILobbyEntryRepository _lobbyEntryRepository =
        lobbyEntryRepository ?? throw new ArgumentNullException(nameof(lobbyEntryRepository));
    private readonly ISecureSecretGenerator _secretGenerator =
        secretGenerator ?? throw new ArgumentNullException(nameof(secretGenerator));
    private readonly ISecretHasher _secretHasher =
        secretHasher ?? throw new ArgumentNullException(nameof(secretHasher));
    private readonly IAuthDomainEventPublisher _eventPublisher =
        eventPublisher ?? throw new ArgumentNullException(nameof(eventPublisher));
    private readonly AuthConfiguration _configuration =
        (configuration ?? throw new ArgumentNullException(nameof(configuration))).Validate();

    public LobbyAdmissionResult Handle(EnterLobbyCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        SessionId sessionId = SessionId.New();
        string accessToken = _secretGenerator.GenerateSessionToken();
        ImmutableArray<byte> tokenHash = _secretHasher.HashSessionToken(accessToken);
        DateTimeOffset issuedAtUtc = command.OccurredAtUtc;
        DateTimeOffset expiresAtUtc = issuedAtUtc + _configuration.SessionTimeToLive;

        PlayerSession session = new(
            sessionId,
            command.PlayerId,
            tokenHash,
            issuedAtUtc,
            expiresAtUtc,
            new ActiveSessionState());
        _sessionRepository.Save(session);

        LobbyEntry lobbyEntry = new(
            command.PlayerId,
            sessionId,
            issuedAtUtc,
            expiresAtUtc);
        _lobbyEntryRepository.Save(lobbyEntry);

        _eventPublisher.Publish(new PlayerEnteredLobbyEvent(lobbyEntry, issuedAtUtc));

        IssuedPlayerSession issuedSession = new(
            sessionId,
            command.PlayerId,
            accessToken,
            issuedAtUtc,
            expiresAtUtc);

        return new LobbyAdmissionResult(issuedSession, lobbyEntry);
    }
}
