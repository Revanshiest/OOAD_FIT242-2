using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public interface IPlayerAccountRepository
{
    AuthResult<PlayerAccount> TryCreate(PlayerAccount account);
    Option<PlayerAccount> FindByPlayerId(PlayerId playerId);
    Option<PlayerAccount> FindByEmail(EmailAddress email);
    bool ExistsByPlayerId(PlayerId playerId);
    bool ExistsByEmail(EmailAddress email);
}
