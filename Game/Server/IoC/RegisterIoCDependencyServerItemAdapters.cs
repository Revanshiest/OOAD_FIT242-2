namespace GameServer.IoC;

using System.Collections.Immutable;
using global::Game;
using GameServer.Games;
using GameServer.Games.Pipeline;

public sealed class RegisterIoCDependencyServerItemAdapters : ICommand
{
    public const string AdapterDependencyKey = "Adapters.IMovingObject";

    public void Execute()
    {
        ImmutableArray<(Type TargetType, Func<object, IMovingObject> CreateAdapter)> adapterRules =
        [
            (typeof(IMovingObject), targetObject => (IMovingObject)targetObject),
            (typeof(IMutableGameItem), targetObject => new GameItemMovingObjectAdapter((IMutableGameItem)targetObject))
        ];

        Ioc.Resolve<ICommand>("IoC.Register", AdapterDependencyKey, (object[] arguments) =>
        {
            var target = arguments[0];
            var rule = adapterRules.FirstOrDefault(adapterRule => adapterRule.TargetType.IsInstanceOfType(target));

            return rule.CreateAdapter?.Invoke(target)
                ?? throw new ArgumentException($"Cannot adapt object of type '{target.GetType()}' to IMovingObject.");
        }).Execute();
    }
}
