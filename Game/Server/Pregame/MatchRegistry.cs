using System.Collections.Concurrent;
using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed class MatchRegistry
{
    private readonly ConcurrentDictionary<MatchId, MatchRecord> _matchesById = new();
    private readonly object _gate = new();
    private ImmutableDictionary<PlayerId, MatchId> _latest = ImmutableDictionary<PlayerId, MatchId>.Empty;
    private ImmutableHashSet<PlayerId> _pending = [];
    private readonly HashSet<MatchId> _pendingIds = [];

    internal PregameResult<MatchRecord> Reserve(EnterMatchCommand request, Func<PregameResult<MatchRecord>> start)
    {
        var ids = request.Players.Select(player => player.PlayerId).ToImmutableHashSet();
        lock (_gate)
        {
            if (ids.IsEmpty || ids.Count != request.Players.Length || _pending.Overlaps(ids)
                || ids.Any(id => FindActiveMatchForPlayer(id).IsSome) || _matchesById.ContainsKey(request.MatchId)
                || !_pendingIds.Add(request.MatchId))
            {
                return PregameResult<MatchRecord>.Fail(PregameErrorCode.PlayerAlreadyInMatch, "Players must be distinct and available.");
            }
            _pending = _pending.Union(ids);
        }

        try
        {
            return start().Map(match =>
            {
                lock (_gate)
                {
                    _matchesById[match.MatchId] = match;
                    _latest = _latest.SetItems(match.Participants.Where(p => !p.IsBot)
                        .Select(p => KeyValuePair.Create(p.PlayerId, match.MatchId)));
                    return match;
                }
            });
        }
        finally
        {
            lock (_gate)
            {
                _pending = _pending.Except(ids);
                _pendingIds.Remove(request.MatchId);
            }
        }
    }

    public Option<MatchRecord> TryGetMatch(MatchId matchId) =>
        _matchesById.TryGetValue(matchId, out MatchRecord? matchRecord)
            ? Option<MatchRecord>.Some(matchRecord)
            : Option<MatchRecord>.None;

    public Option<MatchRecord> FindActiveMatchForPlayer(PlayerId playerId) =>
        FindLatestMatchForPlayer(playerId).Match(
            match => match.Status.CanAdvance ? Option<MatchRecord>.Some(match) : Option<MatchRecord>.None,
            () => Option<MatchRecord>.None);

    public Option<MatchRecord> FindLatestMatchForPlayer(PlayerId playerId)
    {
        lock (_gate)
        {
            return _latest.TryGetValue(playerId, out var id) ? TryGetMatch(id) : Option<MatchRecord>.None;
        }
    }

    public ImmutableArray<MatchRecord> GetActiveMatches() =>
        _matchesById.Values
            .Where(match => match.Status.CanAdvance)
            .ToImmutableArray();

    public ImmutableArray<MatchRecord> GetAllMatches() =>
        _matchesById.Values.ToImmutableArray();

    public void UpdateMatchTick(MatchId matchId, int currentTick)
    {
        _ = _matchesById.TryGetValue(matchId, out MatchRecord? existingMatch)
            && existingMatch.Status.CanAdvance
            && _matchesById.TryUpdate(matchId, existingMatch with { CurrentTick = currentTick }, existingMatch);
    }

    public Option<MatchRecord> CompleteMatch(
        MatchId matchId,
        string? winnerPlayerId,
        string completionReason,
        DateTimeOffset completedAtUtc, ImmutableArray<string> winners = default, int? finalTick = null)
    {
        if (!_matchesById.TryGetValue(matchId, out MatchRecord? existingMatch))
        {
            return Option<MatchRecord>.None;
        }

        if (!existingMatch.Status.CanAdvance)
        {
            return Option<MatchRecord>.Some(existingMatch);
        }

        MatchRecord completedMatch = existingMatch with
        {
            Status = MatchStatus.Completed,
            CompletedAtUtc = completedAtUtc,
            WinnerPlayerId = winnerPlayerId,
            WinnerPlayerIds = winners.IsDefault ? (winnerPlayerId is null ? [] : [winnerPlayerId]) : winners,
            CompletionReason = completionReason
        };

        var final = _matchesById.AddOrUpdate(matchId, completedMatch,
            (_, current) => current.Status.CanAdvance
                ? completedMatch with { CurrentTick = finalTick ?? current.CurrentTick } : current);
        return Option<MatchRecord>.Some(final);
    }

    public bool IsParticipant(MatchId matchId, PlayerId playerId) =>
        TryGetMatch(matchId).Match(
            match => match.IncludesPlayer(playerId),
            () => false);

    public Option<string> GetParticipantShipId(MatchId matchId, PlayerId playerId) =>
        TryGetMatch(matchId).Match(
            match => match.FindParticipant(playerId).Map(participant => participant.ShipId),
            () => Option<string>.None);
}
