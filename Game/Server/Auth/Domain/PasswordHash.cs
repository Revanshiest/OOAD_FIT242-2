using System.Collections.Immutable;

namespace GameServer.Auth.Domain;

public sealed record PasswordHash
{
    public const int MinimumIterations = 10000;
    public const int RequiredSaltLengthBytes = 16;
    public const int RequiredHashLengthBytes = 32;

    public PasswordHash(
        ImmutableArray<byte> salt,
        ImmutableArray<byte> hash,
        int iterations)
    {
        if (salt.IsDefault || salt.Length != RequiredSaltLengthBytes)
        {
            throw new ArgumentException($"Password salt must be exactly {RequiredSaltLengthBytes} bytes.", nameof(salt));
        }

        if (hash.IsDefault || hash.Length != RequiredHashLengthBytes)
        {
            throw new ArgumentException($"Password hash must be exactly {RequiredHashLengthBytes} bytes.", nameof(hash));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, MinimumIterations);

        Salt = salt;
        Hash = hash;
        Iterations = iterations;
    }

    public ImmutableArray<byte> Salt { get; init; }
    public ImmutableArray<byte> Hash { get; init; }
    public int Iterations { get; init; }

    public override string ToString() => "[REDACTED]";
}
