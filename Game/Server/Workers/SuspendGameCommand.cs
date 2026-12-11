namespace GameServer.Workers;

using Game = GameServer.Games.Game;

public sealed class SuspendGameCommand(Game targetGame, TimeProvider timeProvider) : ICommand, IResumableSuspension
{
    private Action? _suspend = () => targetGame.SuspendForExternalEvent(timeProvider.GetUtcNow());

    public bool ResumeRequested => _suspend is null;

    public void RequestResume() => _suspend = null;

    public void Execute() => _suspend?.Invoke();
}
