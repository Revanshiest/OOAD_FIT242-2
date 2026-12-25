using System.Collections.Concurrent;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class InMemoryVerificationChallengeRepository : IVerificationChallengeRepository
{
    private readonly ConcurrentDictionary<VerificationChallengeId, VerificationChallenge> _challengesById = new();
    private readonly ConcurrentDictionary<PlayerId, VerificationChallengeId> _latestChallengeIdByPlayerId = new();
    private readonly ConcurrentDictionary<EmailAddress, VerificationChallengeId> _latestChallengeIdByEmail = new();

    public void Save(VerificationChallenge challenge)
    {
        ArgumentNullException.ThrowIfNull(challenge);

        _challengesById[challenge.ChallengeId] = challenge;
        _latestChallengeIdByPlayerId.AddOrUpdate(
            challenge.PlayerId,
            challenge.ChallengeId,
            (_, existingId) => SelectNewerChallengeId(existingId, challenge));
        _latestChallengeIdByEmail.AddOrUpdate(
            challenge.Email,
            challenge.ChallengeId,
            (_, existingId) => SelectNewerChallengeId(existingId, challenge));
    }

    public Option<VerificationChallenge> FindById(VerificationChallengeId challengeId) =>
        _challengesById.TryGetValue(challengeId, out VerificationChallenge? challenge)
            ? Option<VerificationChallenge>.Some(challenge)
            : Option<VerificationChallenge>.None;

    public Option<VerificationChallenge> FindLatestByPlayerId(PlayerId playerId) =>
        _latestChallengeIdByPlayerId.TryGetValue(playerId, out VerificationChallengeId challengeId)
            ? FindById(challengeId)
            : Option<VerificationChallenge>.None;

    public Option<VerificationChallenge> FindLatestByEmail(EmailAddress email) =>
        _latestChallengeIdByEmail.TryGetValue(email, out VerificationChallengeId challengeId)
            ? FindById(challengeId)
            : Option<VerificationChallenge>.None;

    public bool TryUpdate(VerificationChallenge expectedCurrent, VerificationChallenge updatedChallenge)
    {
        ArgumentNullException.ThrowIfNull(expectedCurrent);
        ArgumentNullException.ThrowIfNull(updatedChallenge);

        return _challengesById.TryUpdate(expectedCurrent.ChallengeId, updatedChallenge, expectedCurrent);
    }

    private VerificationChallengeId SelectNewerChallengeId(
        VerificationChallengeId existingChallengeId,
        VerificationChallenge candidateChallenge) =>
        FindById(existingChallengeId).Match(
            existingChallenge => candidateChallenge.CreatedAtUtc >= existingChallenge.CreatedAtUtc
                ? candidateChallenge.ChallengeId
                : existingChallenge.ChallengeId,
            () => candidateChallenge.ChallengeId);
}
