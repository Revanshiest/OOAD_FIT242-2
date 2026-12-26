using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public interface IVerificationChallengeRepository
{
    void RemoveReservation(VerificationChallengeId challengeId);
    void Save(VerificationChallenge challenge);
    Option<VerificationChallenge> FindById(VerificationChallengeId challengeId);
    Option<VerificationChallenge> FindLatestByPlayerId(PlayerId playerId);
    Option<VerificationChallenge> FindLatestByEmail(EmailAddress email);
    bool TryUpdate(VerificationChallenge expectedCurrent, VerificationChallenge updatedChallenge);
}
