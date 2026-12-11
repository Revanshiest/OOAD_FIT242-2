namespace GameServer.Workers;

internal sealed class GameExecutionScope(ICommand restoreScope) : IDisposable
{
    public static object? CaptureCurrent() =>
        global::Game.IoC.OptionalIocDependency.Resolve<object>("IoC.Scope.Current");

    public static GameExecutionScope? Enter(object? gameScope)
    {
        if (gameScope is null)
        {
            return null;
        }

        var previousScope = Ioc.Resolve<object>("IoC.Scope.Current");
        var restore = Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", previousScope);
        var activate = Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", gameScope);
        try
        {
            activate.Execute();
            return new GameExecutionScope(restore);
        }
        catch
        {
            restore.Execute();
            throw;
        }
    }

    public void Dispose() => restoreScope.Execute();
}
