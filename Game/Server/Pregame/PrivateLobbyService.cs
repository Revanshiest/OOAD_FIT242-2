using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Security.Cryptography;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed class PrivateLobbyService
{
    private const string InviteCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int InviteCodeLength = 6;

    private readonly MatchmakingPool _matchmakingPool;
    private readonly IMatchLauncher _matchCreationPort;
    private readonly DefaultRuleCatalog _ruleCatalog;
    private readonly MatchmakingConfiguration _configuration;
    private readonly AuthDomainEventBus _eventBus;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, PrivateLobby> _lobbiesByCode = new(StringComparer.OrdinalIgnoreCase);

    public PrivateLobbyService(
        MatchmakingPool matchmakingPool,
        IMatchLauncher matchCreationPort,
        DefaultRuleCatalog ruleCatalog,
        MatchmakingConfiguration configuration,
        AuthDomainEventBus eventBus,
        TimeProvider timeProvider)
    {
        _matchmakingPool = matchmakingPool ?? throw new ArgumentNullException(nameof(matchmakingPool));
        _matchCreationPort = matchCreationPort ?? throw new ArgumentNullException(nameof(matchCreationPort));
        _ruleCatalog = ruleCatalog ?? throw new ArgumentNullException(nameof(ruleCatalog));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public PregameResult<PrivateLobby> CreateLobby(AuthenticatedPlayerContext hostPlayer, GameRuleSetId ruleSetId)
    {
        ArgumentNullException.ThrowIfNull(hostPlayer);

        if (_ruleCatalog.TryGetPreset(ruleSetId).Match(_ => false, () => true))
        {
            return PregameResult<PrivateLobby>.Fail(
                PregameErrorCode.RuleSetNotFound,
                $"Rule set '{ruleSetId}' was not found.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string inviteCode = GenerateUniqueInviteCode();
        PrivateLobby lobby = new(
            inviteCode,
            hostPlayer,
            ruleSetId,
            PrivateLobbyStatus.Open,
            now,
            now.Add(_configuration.PrivateLobbyTimeToLive));
        _lobbiesByCode[inviteCode] = lobby;
        return PregameResult<PrivateLobby>.Success(lobby);
    }

    public PregameResult<PrivateLobbyJoinResult> JoinLobby(AuthenticatedPlayerContext guestPlayer, string rawInviteCode)
    {
        ArgumentNullException.ThrowIfNull(guestPlayer);

        string inviteCode = NormalizeInviteCode(rawInviteCode);
        if (inviteCode.Length != InviteCodeLength)
        {
            return PregameResult<PrivateLobbyJoinResult>.Fail(
                PregameErrorCode.InvalidInviteCode,
                "Invite code must contain 6 valid characters.");
        }

        var existingLobby = GetLobby(inviteCode).GetValueOrDefault(null!);
        if (existingLobby is null)
        {
            return PregameResult<PrivateLobbyJoinResult>.Fail(PregameErrorCode.LobbyNotFound, "Lobby not found.");
        }

        if (existingLobby.Status.Rejection is { } rejection)
        {
            return PregameResult<PrivateLobbyJoinResult>.Fail(rejection.ErrorCode, rejection.Message);
        }

        if (existingLobby.Guests.Any(guest => guest.PlayerId == guestPlayer.PlayerId))
        {
            return PregameResult<PrivateLobbyJoinResult>.Fail(PregameErrorCode.PlayerAlreadyQueued, "Guest already joined.");
        }

        if (existingLobby.HostPlayer.PlayerId == guestPlayer.PlayerId)
        {
            return PregameResult<PrivateLobbyJoinResult>.Fail(
                PregameErrorCode.CannotJoinOwnLobby,
                "Host player cannot join their own private lobby as a guest.");
        }

        var guests = existingLobby.Guests.Add(guestPlayer);
        ImmutableArray<AuthenticatedPlayerContext> players = [existingLobby.HostPlayer, .. guests];
        var selected = _matchmakingPool.SelectLineup(existingLobby.RuleSetId, players);
        var matchedLobby = existingLobby with
        {
            Guests = guests,
            GuestPlayerId = guestPlayer.PlayerId,
            MatchId = selected.Match(command => (MatchId?)command.MatchId, () => null),
            Status = selected.IsSome ? PrivateLobbyStatus.Matched : PrivateLobbyStatus.Open
        };

        if (!_lobbiesByCode.TryUpdate(inviteCode, matchedLobby, existingLobby))
        {
            return PregameResult<PrivateLobbyJoinResult>.Fail(
                PregameErrorCode.LobbyAlreadyMatched,
                "Private lobby was already claimed by another player.");
        }

        if (selected.IsNone)
        {
            return PregameResult<PrivateLobbyJoinResult>.Success(new(matchedLobby, null));
        }

        var enterCommand = selected.GetValueOrDefault(null!);
        GameRuleSet effectiveRuleSet = _ruleCatalog.BuildEffectiveRuleSet(
            matchedLobby.RuleSetId,
            matchedLobby.EffectiveApprovedRules);

        return _matchCreationPort
            .CreateAndLaunchMatch(enterCommand, [], effectiveRuleSet)
            .Match(
                matchRecord =>
                {
                    _matchmakingPool.ClearSearches(enterCommand.Players);
                    return PregameResult<PrivateLobbyJoinResult>.Success(new PrivateLobbyJoinResult(matchedLobby, matchRecord));
                },
                failure =>
                {
                    _ = _lobbiesByCode.TryUpdate(inviteCode, existingLobby, matchedLobby);
                    return PregameResult<PrivateLobbyJoinResult>.Fail(failure.ErrorCode, failure.Message);
                });
    }

    public PregameResult<RuleSelectionReadModel> ApproveLobbyRule(
        AuthenticatedPlayerContext actorPlayer,
        string rawInviteCode,
        GameRuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(actorPlayer);
        ArgumentNullException.ThrowIfNull(rule);

        return _ruleCatalog.Book.Validate(rule).Match(
            normalized => ApplyRule(actorPlayer, rawInviteCode, normalized),
            () => PregameResult<RuleSelectionReadModel>.Fail(PregameErrorCode.InvalidRule, "Unsupported rule or value."));
    }

    private PregameResult<RuleSelectionReadModel> ApplyRule(AuthenticatedPlayerContext actorPlayer,
        string rawInviteCode, GameRuleDefinition rule)
    {
        return GetEditableHostLobby(actorPlayer, rawInviteCode).Match(
            existingLobby =>
            {
                ImmutableArray<GameRuleDefinition> updatedRules =
                    DefaultRuleCatalog.MergeRuleDefinition(existingLobby.EffectiveApprovedRules, rule);
                var saved = SaveChanges(existingLobby, updatedRules);
                if (saved.IsFailure) return saved;
                var now = _timeProvider.GetUtcNow();
                _eventBus.Publish(new RuleProcessingStartedEvent(actorPlayer.PlayerId, existingLobby.RuleSetId, rule, now));
                _eventBus.Publish(new SelectedRuleIncludedInGameRulesEvent(existingLobby.RuleSetId, rule, now));

                return saved;
            },
            failure => PregameResult<RuleSelectionReadModel>.Fail(failure.ErrorCode, failure.Message));
    }

    public PregameResult<RuleSelectionReadModel> ReplaceSelection(AuthenticatedPlayerContext player,
        string code, IEnumerable<GameRuleDefinition> selection) =>
        GetEditableHostLobby(player, code).Match(
            lobby => _ruleCatalog.Book.Normalize(selection).Match(
                changes => SaveChanges(lobby, changes),
                failure => PregameResult<RuleSelectionReadModel>.Fail(failure.ErrorCode, failure.Message)),
            failure => PregameResult<RuleSelectionReadModel>.Fail(failure.ErrorCode, failure.Message));

    private PregameResult<RuleSelectionReadModel> SaveChanges(PrivateLobby lobby, ImmutableArray<GameRuleDefinition> changes) =>
        _lobbiesByCode.TryUpdate(lobby.InviteCode, lobby with { ApprovedRules = changes }, lobby)
            ? PregameResult<RuleSelectionReadModel>.Success(
                _ruleCatalog.CreateReadModelForLobby(lobby.HostPlayer, lobby.RuleSetId, changes, _timeProvider.GetUtcNow()))
            : PregameResult<RuleSelectionReadModel>.Fail(PregameErrorCode.InvalidRule, "Lobby changed concurrently.");

    public PregameResult<RuleSelectionReadModel> RemoveLobbyRule(
        AuthenticatedPlayerContext actorPlayer,
        string rawInviteCode,
        string ruleId)
    {
        ArgumentNullException.ThrowIfNull(actorPlayer);

        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return PregameResult<RuleSelectionReadModel>.Fail(
                PregameErrorCode.InvalidRule,
                "Rule identifier must not be empty.");
        }

        return GetEditableHostLobby(actorPlayer, rawInviteCode).Match(
            existingLobby =>
            {
                ImmutableArray<GameRuleDefinition> updatedRules =
                    DefaultRuleCatalog.RemoveRuleById(existingLobby.EffectiveApprovedRules, ruleId);
                return SaveChanges(existingLobby, updatedRules);
            },
            failure => PregameResult<RuleSelectionReadModel>.Fail(failure.ErrorCode, failure.Message));
    }

    public PregameResult<RuleSelectionReadModel> GetLobbyRulesReadModel(
        AuthenticatedPlayerContext actorPlayer,
        string rawInviteCode)
    {
        ArgumentNullException.ThrowIfNull(actorPlayer);

        return GetLobby(rawInviteCode).Match(
            lobby => PregameResult<RuleSelectionReadModel>.Success(
                _ruleCatalog.CreateReadModelForLobby(
                    actorPlayer,
                    lobby.RuleSetId,
                    lobby.EffectiveApprovedRules,
                    _timeProvider.GetUtcNow())),
            () => PregameResult<RuleSelectionReadModel>.Fail(
                PregameErrorCode.LobbyNotFound,
                "Private lobby with the specified invite code was not found."));
    }

    private PregameResult<PrivateLobby> GetEditableHostLobby(
        AuthenticatedPlayerContext actorPlayer,
        string rawInviteCode)
    {
        string inviteCode = NormalizeInviteCode(rawInviteCode);
        if (inviteCode.Length != InviteCodeLength)
        {
            return PregameResult<PrivateLobby>.Fail(
                PregameErrorCode.InvalidInviteCode,
                "Invite code must contain 6 valid characters.");
        }

        return GetLobby(inviteCode).Match(
            lobby =>
            {
                if (lobby.Status.Rejection is { } failure)
                    return PregameResult<PrivateLobby>.Fail(failure.ErrorCode, failure.Message);

                return lobby.HostPlayer.PlayerId == actorPlayer.PlayerId
                    ? PregameResult<PrivateLobby>.Success(lobby)
                    : PregameResult<PrivateLobby>.Fail(PregameErrorCode.NotLobbyOwner, "Only the host can edit the lobby.");
            },
            () => PregameResult<PrivateLobby>.Fail(
                PregameErrorCode.LobbyNotFound,
                "Private lobby with the specified invite code was not found."));
    }

    public PregameResult<PrivateLobby> CloseLobby(AuthenticatedPlayerContext actorPlayer, string rawInviteCode)
    {
        ArgumentNullException.ThrowIfNull(actorPlayer);

        return GetEditableHostLobby(actorPlayer, rawInviteCode).Match(lobby =>
        {
            var closed = lobby with { Status = PrivateLobbyStatus.Closed };
            return _lobbiesByCode.TryUpdate(lobby.InviteCode, closed, lobby)
                ? PregameResult<PrivateLobby>.Success(closed)
                : PregameResult<PrivateLobby>.Fail(PregameErrorCode.LobbyAlreadyMatched, "Lobby changed concurrently.");
        }, failure => PregameResult<PrivateLobby>.Fail(failure.ErrorCode, failure.Message));
    }

    public Option<PrivateLobby> GetLobby(string rawInviteCode)
    {
        string inviteCode = NormalizeInviteCode(rawInviteCode);
        if (!_lobbiesByCode.TryGetValue(inviteCode, out PrivateLobby? existingLobby))
        {
            return Option<PrivateLobby>.None;
        }

        if (existingLobby.Status == PrivateLobbyStatus.Open && _timeProvider.GetUtcNow() > existingLobby.ExpiresAtUtc)
        {
            PrivateLobby expiredLobby = existingLobby with { Status = PrivateLobbyStatus.Expired };
            _ = _lobbiesByCode.TryUpdate(inviteCode, expiredLobby, existingLobby);
            return Option<PrivateLobby>.Some(expiredLobby);
        }

        return Option<PrivateLobby>.Some(existingLobby);
    }

    private string GenerateUniqueInviteCode() =>
        Enumerable.Range(0, 16)
            .Select(_ => GenerateRandomInviteCode())
            .FirstOrDefault(candidate => !_lobbiesByCode.ContainsKey(candidate))
        ?? GenerateRandomInviteCode();

    private static string GenerateRandomInviteCode()
    {
        char[] characters = Enumerable.Range(0, InviteCodeLength)
            .Select(_ => InviteCodeAlphabet[RandomNumberGenerator.GetInt32(InviteCodeAlphabet.Length)])
            .ToArray();
        return new string(characters);
    }

    private static string NormalizeInviteCode(string rawInviteCode) =>
        (rawInviteCode ?? string.Empty).Trim().ToUpperInvariant();
}
