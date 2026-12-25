namespace GameServer.Auth.Ports;

public interface ISecureSecretGenerator
{
    string GenerateNumericCode(int length);
    string GenerateSessionToken();
}
