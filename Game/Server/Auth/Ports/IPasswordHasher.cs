using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public interface IPasswordHasher
{
    PasswordHash Hash(PlayerPassword password);
    bool Verify(string candidatePassword, PasswordHash expectedHash);
    bool VerifyAgainstDummy(string candidatePassword);
}
