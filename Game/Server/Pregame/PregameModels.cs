using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public enum MatchStatus
{
    Active,
    Completed,
    Cancelled
}

public enum PrivateLobbyStatus
{
    Open,
    Matched,
    Closed,
    Expired
}

public enum PregameErrorCode
{
    Unauthorized,
    InvalidRuleSet,
    InvalidRule,
    RuleSetNotFound,
    InvalidInviteCode,
    PlayerAlreadyQueued,
    PlayerNotQueued,
    PlayerAlreadyInMatch,
    LobbyNotFound,
    LobbyExpired,
    LobbyClosed,
    LobbyAlreadyMatched,
    CannotJoinOwnLobby,
    NotLobbyOwner,
    MatchNotFound,
    NotMatchParticipant,
    NoWorkersAvailable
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

public sealed record MatchParticipant(PlayerId PlayerId, string ShipId, bool IsBot);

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
    public ImmutableArray<GameRuleDefinition> EffectiveApprovedRules =>
        ApprovedRules.IsDefault ? [] : ApprovedRules;
}

public sealed record PrivateLobbyJoinResult(PrivateLobby Lobby, MatchRecord Match);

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
