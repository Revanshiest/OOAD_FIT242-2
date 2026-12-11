namespace GameServer.Workers;

using Game = GameServer.Games.Game;

public interface IResumableSuspension
{
    bool ResumeRequested { get; }

    void RequestResume();
}
