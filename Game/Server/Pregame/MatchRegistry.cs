using System.Collections.Concurrent;
using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed class MatchRegistry
{
    private readonly ConcurrentDictionary<MatchId, MatchRecord> _matchesById = new();
    private readonly ConcurrentDictionary<PlayerId, MatchId> _activeMatchByPlayerId = new();
    private readonly ConcurrentDictionary<PlayerId, MatchId> _latestMatchByPlayerId = new();

    public void RegisterMatch(MatchRecord matchRecord)
    {
        ArgumentNullException.ThrowIfNull(matchRecord);

        _matchesById[matchRecord.MatchId] = matchRecord;
        _ = matchRecord.Participants
            .Where(participant => !participant.IsBot)
            .Aggregate(
                0,
                (count, participant) =>
                {
                    _activeMatchByPlayerId[participant.PlayerId] = matchRecord.MatchId;
                    _latestMatchByPlayerId[participant.PlayerId] = matchRecord.MatchId;
                    return count + 1;
                });
    }

    public Option<MatchRecord> TryGetMatch(MatchId matchId) =>
        _matchesById.TryGetValue(matchId, out MatchRecord? matchRecord)
            ? Option<MatchRecord>.Some(matchRecord)
            : Option<MatchRecord>.None;

    public Option<MatchRecord> FindActiveMatchForPlayer(PlayerId playerId) =>
        _activeMatchByPlayerId.TryGetValue(playerId, out MatchId matchId)
            ? TryGetMatch(matchId).Match(
                match => match.Status == MatchStatus.Active
                    ? Option<MatchRecord>.Some(match)
                    : Option<MatchRecord>.None,
                () => Option<MatchRecord>.None)
            : Option<MatchRecord>.None;

    public Option<MatchRecord> FindLatestMatchForPlayer(PlayerId playerId) =>
        _latestMatchByPlayerId.TryGetValue(playerId, out MatchId matchId)
            ? TryGetMatch(matchId)
            : Option<MatchRecord>.None;

    public ImmutableArray<MatchRecord> GetActiveMatches() =>
        _matchesById.Values
            .Where(match => match.Status == MatchStatus.Active)
            .ToImmutableArray();

    public ImmutableArray<MatchRecord> GetAllMatches() =>
        _matchesById.Values.ToImmutableArray();

    public void UpdateMatchTick(MatchId matchId, int currentTick)
    {
        _ = _matchesById.TryGetValue(matchId, out MatchRecord? existingMatch)
            && existingMatch.Status == MatchStatus.Active
            && _matchesById.TryUpdate(matchId, existingMatch with { CurrentTick = currentTick }, existingMatch);
    }

    public Option<MatchRecord> CompleteMatch(
        MatchId matchId,
        string? winnerPlayerId,
        string completionReason,
        DateTimeOffset completedAtUtc)
    {
        if (!_matchesById.TryGetValue(matchId, out MatchRecord? existingMatch))
        {
            return Option<MatchRecord>.None;
        }

        if (existingMatch.Status != MatchStatus.Active)
        {
            return Option<MatchRecord>.Some(existingMatch);
        }

        MatchRecord completedMatch = existingMatch with
        {
            Status = MatchStatus.Completed,
            CompletedAtUtc = completedAtUtc,
            WinnerPlayerId = winnerPlayerId,
            CompletionReason = completionReason
        };

        _ = _matchesById.TryUpdate(matchId, completedMatch, existingMatch);
        _ = existingMatch.Participants
            .Where(participant => !participant.IsBot)
            .Aggregate(
                0,
                (count, participant) =>
                {
                    _activeMatchByPlayerId.TryRemove(new KeyValuePair<PlayerId, MatchId>(participant.PlayerId, matchId));
                    return count + 1;
                });

        return Option<MatchRecord>.Some(completedMatch);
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
