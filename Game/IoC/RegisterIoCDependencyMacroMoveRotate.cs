namespace Game.IoC;

public sealed class RegisterIoCDependencyMacroMoveRotate : ICommand
{
    public void Execute()
    {
        new GameRuleRegistrar().RegisterSpecifications(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Macro.Move"] = "Specs.Move",
            ["Macro.Rotate"] = "Specs.Rotate"
        });
    }
}
