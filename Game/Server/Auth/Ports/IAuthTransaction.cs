namespace GameServer.Auth.Ports;

public interface IAuthTransaction
{
    TResult Execute<TResult>(Func<TResult> operation);
}
