namespace GameServer.Resharding;

using Game = GameServer.Games.Game;

public interface IGameSnapshotMerger
{
    void MergeInto(Game game, GameSnapshot snapshot);
}
