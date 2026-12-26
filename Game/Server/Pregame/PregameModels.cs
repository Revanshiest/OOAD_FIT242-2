using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed record MatchStatus
{
    private MatchStatus(string name, bool canAdvance) => (Name, CanAdvance) = (name, canAdvance);
    public string Name { get; }
    public bool CanAdvance { get; }
    public static MatchStatus Active { get; } = new(nameof(Active), true);
    public static MatchStatus Completed { get; } = new(nameof(Completed), false);
    public static MatchStatus Cancelled { get; } = new(nameof(Cancelled), false);
    public override string ToString() => Name;
}

public sealed record PrivateLobbyStatus
{
    private PrivateLobbyStatus(string name, PregameFailure? rejection = null) => (Name, Rejection) = (name, rejection);
    public string Name { get; }
    public PregameFailure? Rejection { get; }
    public static PrivateLobbyStatus Open { get; } = new(nameof(Open));
    public static PrivateLobbyStatus Matched { get; } = new(nameof(Matched),
        new(PregameErrorCode.LobbyAlreadyMatched, "Lobby is already matched."));
    public static PrivateLobbyStatus Closed { get; } = new(nameof(Closed),
        new(PregameErrorCode.LobbyClosed, "Lobby is closed."));
    public static PrivateLobbyStatus Expired { get; } = new(nameof(Expired),
        new(PregameErrorCode.LobbyExpired, "Invitation has expired."));
    public override string ToString() => Name;
}

public readonly record struct PregameErrorCode(string Value)
{
    public static PregameErrorCode Unauthorized => new(nameof(Unauthorized));
    public static PregameErrorCode InvalidRuleSet => new(nameof(InvalidRuleSet));
    public static PregameErrorCode InvalidRule => new(nameof(InvalidRule));
    public static PregameErrorCode RuleSetNotFound => new(nameof(RuleSetNotFound));
    public static PregameErrorCode InvalidInviteCode => new(nameof(InvalidInviteCode));
    public static PregameErrorCode PlayerAlreadyQueued => new(nameof(PlayerAlreadyQueued));
    public static PregameErrorCode PlayerNotQueued => new(nameof(PlayerNotQueued));
    public static PregameErrorCode PlayerAlreadyInMatch => new(nameof(PlayerAlreadyInMatch));
    public static PregameErrorCode LobbyNotFound => new(nameof(LobbyNotFound));
    public static PregameErrorCode LobbyExpired => new(nameof(LobbyExpired));
    public static PregameErrorCode LobbyClosed => new(nameof(LobbyClosed));
    public static PregameErrorCode LobbyAlreadyMatched => new(nameof(LobbyAlreadyMatched));
    public static PregameErrorCode CannotJoinOwnLobby => new(nameof(CannotJoinOwnLobby));
    public static PregameErrorCode NotLobbyOwner => new(nameof(NotLobbyOwner));
    public static PregameErrorCode MatchNotFound => new(nameof(MatchNotFound));
    public static PregameErrorCode NotMatchParticipant => new(nameof(NotMatchParticipant));
    public static PregameErrorCode NoWorkersAvailable => new(nameof(NoWorkersAvailable));

    public override string ToString() => Value;
}

public sealed record PregameFailure(PregameErrorCode ErrorCode, string Message);

public sealed record PregameResult<TValue>
{
    private readonly TValue? _value;
    private readonly PregameFailure? _failure;

    private PregameResult(TValue value)
    {
        _value = value;
        IsSuccess = true;
    }

    private PregameResult(PregameFailure failure)
    {
        _failure = failure;
        IsSuccess = false;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    public static PregameResult<TValue> Success(TValue value) => new(value);

    public static PregameResult<TValue> Fail(PregameErrorCode errorCode, string message) =>
        new(new PregameFailure(errorCode, message));

    public TResult Match<TResult>(
        Func<TValue, TResult> onSuccess,
        Func<PregameFailure, TResult> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);

        return IsSuccess ? onSuccess(_value!) : onFailure(_failure!);
    }

    public PregameResult<TNext> Map<TNext>(Func<TValue, TNext> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);

        return IsSuccess
            ? PregameResult<TNext>.Success(transform(_value!))
            : PregameResult<TNext>.Fail(_failure!.ErrorCode, _failure.Message);
    }
}

public sealed record MatchParticipant(PlayerId PlayerId, string ShipId, bool IsBot, string TeamId = "");

public sealed record MatchRecord(
    MatchId MatchId,
    GameRuleSetId RuleSetId,
    GameRuleSet RuleSet,
    ImmutableArray<MatchParticipant> Participants,
    MatchStatus Status,
    int ThreadId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? CompletedAtUtc = null,
    string? WinnerPlayerId = null,
    string? CompletionReason = null,
    int CurrentTick = 0,
    int MaxTicks = 1800)
{
    public ImmutableArray<string> WinnerPlayerIds { get; init; } = WinnerPlayerId is null ? [] : [WinnerPlayerId];

    public bool IncludesPlayer(PlayerId playerId) =>
        Participants.Any(participant => participant.PlayerId == playerId);

    public bool IncludesBot =>
        Participants.Any(participant => participant.IsBot);

    public Option<MatchParticipant> FindParticipant(PlayerId playerId)
    {
        MatchParticipant? matchedParticipant = Participants
            .FirstOrDefault(participant => participant.PlayerId == playerId);
        return matchedParticipant is null
            ? Option<MatchParticipant>.None
            : Option<MatchParticipant>.Some(matchedParticipant);
    }
}

public sealed record MatchmakingEntry(
    AuthenticatedPlayerContext Player,
    GameRuleSetId RuleSetId,
    DateTimeOffset EnqueuedAtUtc);

public sealed record MatchmakingSearchStatus(
    string State,
    GameRuleSetId? RuleSetId,
    DateTimeOffset? EnqueuedAtUtc,
    MatchId? MatchId,
    bool IsBotMatch,
    int QueuePosition,
    int ElapsedSeconds,
    bool FallbackToBotEligible);

public sealed record PrivateLobby(
    string InviteCode,
    AuthenticatedPlayerContext HostPlayer,
    GameRuleSetId RuleSetId,
    PrivateLobbyStatus Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    PlayerId? GuestPlayerId = null,
    MatchId? MatchId = null,
    ImmutableArray<GameRuleDefinition> ApprovedRules = default)
{
    public ImmutableArray<AuthenticatedPlayerContext> Guests { get; init; } = [];
    public ImmutableArray<GameRuleDefinition> EffectiveApprovedRules =>
        ApprovedRules.IsDefault ? [] : ApprovedRules;
}

public sealed record PrivateLobbyJoinResult(PrivateLobby Lobby, MatchRecord? Match);

public sealed record MatchmakingConfiguration(
    TimeSpan BotFallbackTimeout,
    TimeSpan PrivateLobbyTimeToLive,
    TimeSpan MatchTickInterval,
    int ArenaWidth,
    int ArenaHeight,
    int DefaultMaxTicks,
    int ShipTurnRateDegrees,
    int ShipMaxSpeed,
    int ShipAccelerationStep,
    int ProjectileSpeed,
    int ProjectileDamage,
    int ProjectileLifetimeTicks,
    int FireCooldownTicks,
    int ShipMaxHealth,
    int ShipCollisionRadius,
    int ProjectileCollisionRadius,
    int MeteoriteCollisionRadius,
    int DefaultMeteoriteCount,
    int PickupSpawnIntervalTicks,
    int PickupHealAmount)
{
    public static MatchmakingConfiguration CreateDefault() =>
        new(
            BotFallbackTimeout: TimeSpan.FromSeconds(20),
            PrivateLobbyTimeToLive: TimeSpan.FromMinutes(10),
            MatchTickInterval: TimeSpan.FromMilliseconds(100),
            ArenaWidth: 1200,
            ArenaHeight: 800,
            DefaultMaxTicks: 1800,
            ShipTurnRateDegrees: 15,
            ShipMaxSpeed: 16,
            ShipAccelerationStep: 3,
            ProjectileSpeed: 28,
            ProjectileDamage: 20,
            ProjectileLifetimeTicks: 48,
            FireCooldownTicks: 5,
            ShipMaxHealth: 100,
            ShipCollisionRadius: 22,
            ProjectileCollisionRadius: 8,
            MeteoriteCollisionRadius: 34,
            DefaultMeteoriteCount: 4,
            PickupSpawnIntervalTicks: 120,
            PickupHealAmount: 20);
}
