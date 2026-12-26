using GameServer.Auth.Domain;
using GameServer.Auth.Ports;
using static GameServer.Auth.Infrastructure.MemoryAuthDatabase;

namespace GameServer.Auth.Infrastructure;

public sealed class InMemoryVerificationChallengeRepository : IVerificationChallengeRepository
{
    private readonly MemoryAuthDatabase _database;

    public InMemoryVerificationChallengeRepository() : this(new MemoryAuthDatabase())
    {
    }

    internal InMemoryVerificationChallengeRepository(MemoryAuthDatabase database) => _database = database;

    public void RemoveReservation(VerificationChallengeId challengeId) =>
        _database.TryWrite(data => data.Challenges.GetValueOrDefault(challengeId)?.LifecycleState.Status == ChallengeLifecycleStatus.Delivering,
            data => data with { Challenges = data.Challenges.Remove(challengeId) });

    public void Save(VerificationChallenge challenge)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        _database.Write(data => data with { Challenges = data.Challenges.SetItem(challenge.ChallengeId, challenge) });
    }

    public Option<VerificationChallenge> FindById(VerificationChallengeId challengeId) =>
        _database.Read(data => Optional(data.Challenges.GetValueOrDefault(challengeId)));

    public Option<VerificationChallenge> FindLatestByPlayerId(PlayerId playerId) =>
        Latest(challenge => challenge.PlayerId == playerId);

    public Option<VerificationChallenge> FindLatestByEmail(EmailAddress email) =>
        Latest(challenge => challenge.Email == email);

    private Option<VerificationChallenge> Latest(Func<VerificationChallenge, bool> matches) =>
        _database.Read(data => Optional(data.Challenges.Values.Where(matches).MaxBy(challenge => challenge.CreatedAtUtc)));

    public bool TryUpdate(VerificationChallenge expectedCurrent, VerificationChallenge updatedChallenge)
    {
        ArgumentNullException.ThrowIfNull(expectedCurrent);
        ArgumentNullException.ThrowIfNull(updatedChallenge);
        return _database.TryWrite(data => data.Challenges.GetValueOrDefault(expectedCurrent.ChallengeId) == expectedCurrent,
            data => data with { Challenges = data.Challenges.SetItem(expectedCurrent.ChallengeId, updatedChallenge) });
    }
}
