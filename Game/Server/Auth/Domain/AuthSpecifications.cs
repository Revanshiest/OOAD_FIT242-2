namespace GameServer.Auth.Domain;

public interface ISpecification<in TCandidate>
{
    bool IsSatisfiedBy(TCandidate candidate);
}

public sealed class ResendCooldownElapsedSpecification(
    DateTimeOffset currentUtc,
    TimeSpan cooldownDuration) : ISpecification<VerificationChallenge>
{
    public bool IsSatisfiedBy(VerificationChallenge candidate) =>
        currentUtc >= candidate.CreatedAtUtc + cooldownDuration;
}

public sealed class ChallengeNotExpiredSpecification(DateTimeOffset currentUtc) : ISpecification<VerificationChallenge>
{
    public bool IsSatisfiedBy(VerificationChallenge candidate) =>
        !candidate.IsExpiredAt(currentUtc);
}

public sealed class ActiveSessionSpecification(DateTimeOffset currentUtc) : ISpecification<PlayerSession>
{
    public bool IsSatisfiedBy(PlayerSession candidate) =>
        candidate.ValidateActiveAt(currentUtc).IsSuccess;
}
