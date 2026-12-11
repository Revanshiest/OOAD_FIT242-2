namespace GameServer.Workers;

public interface ICommandFailureHandler
{
    void Handle(ICommand command, Exception exception);
}
