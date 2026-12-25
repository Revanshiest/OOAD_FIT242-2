using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private readonly int _iterations;
    private readonly PasswordHash _dummyHash;

    public Pbkdf2PasswordHasher(int iterations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, PasswordHash.MinimumIterations);

        _iterations = iterations;
        _dummyHash = new PasswordHash(
            new byte[PasswordHash.RequiredSaltLengthBytes].ToImmutableArray(),
            new byte[PasswordHash.RequiredHashLengthBytes].ToImmutableArray(),
            iterations);
    }

    public PasswordHash Hash(PlayerPassword password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(PasswordHash.RequiredSaltLengthBytes);
        byte[] derivedKey = DeriveKey(password.Value, salt, _iterations);
        return new PasswordHash(salt.ToImmutableArray(), derivedKey.ToImmutableArray(), _iterations);
    }

    public bool Verify(string candidatePassword, PasswordHash expectedHash)
    {
        ArgumentNullException.ThrowIfNull(expectedHash);

        string safeCandidate = candidatePassword ?? string.Empty;
        bool isWithinBounds = safeCandidate.Length > 0 && safeCandidate.Length <= PlayerPassword.MaximumLength;
        byte[] derivedKey = DeriveKey(
            isWithinBounds ? safeCandidate : "placeholder-password",
            expectedHash.Salt.AsSpan(),
            expectedHash.Iterations);

        return isWithinBounds
            && CryptographicOperations.FixedTimeEquals(derivedKey, expectedHash.Hash.AsSpan());
    }

    public bool VerifyAgainstDummy(string candidatePassword)
    {
        _ = Verify(candidatePassword, _dummyHash);
        return false;
    }

    private static byte[] DeriveKey(string password, ReadOnlySpan<byte> salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            PasswordHash.RequiredHashLengthBytes);
}
