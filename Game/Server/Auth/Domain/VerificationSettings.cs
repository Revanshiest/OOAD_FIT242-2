namespace GameServer.Auth.Domain;

public sealed record VerificationSettings(int CodeLength, TimeSpan TimeToLive, int MaximumAttempts, TimeSpan ResendCooldown)
{
    public VerificationSettings Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(CodeLength, VerificationCodeFormat.MinimumCodeLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(CodeLength, VerificationCodeFormat.MaximumCodeLength);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(TimeToLive, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(ResendCooldown, TimeSpan.Zero);
        return this;
    }
}
