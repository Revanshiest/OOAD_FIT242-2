namespace Game.Tests;

using App;
using App.Scopes;

public sealed class IoCTestScope : IDisposable
{
    private readonly ICommand _restore;

    private IoCTestScope(ICommand restore) => _restore = restore;

    public static IoCTestScope Initialize()
    {
        new InitCommand().Execute();
        var originalScope = Ioc.Resolve<object>("IoC.Scope.Current");
        var restore = Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", originalScope);
        var testScope = Ioc.Resolve<object>("IoC.Scope.Create");
        Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", testScope).Execute();
        return new IoCTestScope(restore);
    }

    public void Dispose() => _restore.Execute();
}
