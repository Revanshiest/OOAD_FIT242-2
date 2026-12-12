using Game.AdapterGenerator;
using Game.Commands;
using Game.IoC;

namespace Game.Tests;

public class AdapterGeneratorIntegrationTests : IDisposable
{
    private readonly IoCTestScope _scope = IoCTestScope.Initialize();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void GenerateAndRegister_RegistersAdapterForMoveCommand()
    {
        var assemblies = new[] { typeof(MoveCommand).Assembly };
        var scanner = new CommandScanner();
        var sourceBuilder = new AdapterSourceBuilder();
        var compiler = new RoslynAdapterCompiler();
        var registrar = new IoCDependencyRegistrar();

        var generator = new Game.AdapterGenerator.AdapterGenerator(
            scanner, sourceBuilder, compiler, registrar, assemblies);

        generator.GenerateAndRegister();

        var moveMetadata = scanner.Scan(assemblies)
            .First(m => m.CommandType == typeof(MoveCommand));

        var gameObject = new Dictionary<string, object>();
        var adapter = Ioc.Resolve<object>(moveMetadata.AdapterDependencyKey, gameObject);

        Assert.NotNull(adapter);
        Assert.True(typeof(IMovingObject).IsAssignableFrom(adapter.GetType()));
    }

    [Fact]
    public void GenerateAndRegister_RegistersCommandForMoveCommand()
    {
        var assemblies = new[] { typeof(MoveCommand).Assembly };
        var scanner = new CommandScanner();
        var sourceBuilder = new AdapterSourceBuilder();
        var compiler = new RoslynAdapterCompiler();
        var registrar = new IoCDependencyRegistrar();

        var generator = new Game.AdapterGenerator.AdapterGenerator(
            scanner, sourceBuilder, compiler, registrar, assemblies);

        generator.GenerateAndRegister();

        var moveMetadata = scanner.Scan(assemblies)
            .First(m => m.CommandType == typeof(MoveCommand));

        var gameObject = new Dictionary<string, object>();

        var position = new Vector(new int[] { 1, 2 });
        var speed = new Vector(new int[] { 3, 4 });

        Ioc.Resolve<ICommand>("IoC.Register", "Properties.Position",
            (object[] args) => (object)position).Execute();
        Ioc.Resolve<ICommand>("IoC.Register", "Properties.Speed",
            (object[] args) => (object)speed).Execute();
        Ioc.Resolve<ICommand>("IoC.Register", "Properties.Position.Set",
            (object[] args) => (object)new EmptyCommand()).Execute();

        var command = Ioc.Resolve<ICommand>(moveMetadata.CommandDependencyKey, gameObject);

        Assert.NotNull(command);
        Assert.IsType<MoveCommand>(command);
    }

    [Fact]
    public void GenerateAndRegister_ViaRegisterCommand_Works()
    {
        var assemblies = new[] { typeof(MoveCommand).Assembly };

        var registerCommand = new RegisterIoCDependencyAdapterGenerator(assemblies);
        registerCommand.Execute();

        var scanner = new CommandScanner();
        var moveMetadata = scanner.Scan(assemblies)
            .First(m => m.CommandType == typeof(MoveCommand));

        var gameObject = new Dictionary<string, object>();
        var adapter = Ioc.Resolve<object>(moveMetadata.AdapterDependencyKey, gameObject);

        Assert.NotNull(adapter);
    }
    [Fact]
    public void GeneratedAdapter_ForwardsIndexerArgumentsAndValueToIoC()
    {
        var metadata = new CommandMetadata(typeof(MoveCommand), typeof(IIndexedItem), typeof(MoveCommand).GetConstructors()[0]);
        var compiler = new RoslynAdapterCompiler();
        var assembly = compiler.Compile(new AdapterSourceBuilder().BuildAdapterSource(metadata), [typeof(IIndexedItem).Assembly]);
        var item = new Dictionary<string, object>();
        var indexedValues = new Dictionary<int, string> { [1] = "one" };

        Ioc.Resolve<ICommand>("IoC.Register", "Properties.Item",
            (object[] arguments) => indexedValues[(int)arguments[1]]).Execute();
        Ioc.Resolve<ICommand>("IoC.Register", "Properties.Item.Set",
            (object[] arguments) => new SetIndexCommand(indexedValues, (int)arguments[1], (string)arguments[2])).Execute();

        var instance = Activator.CreateInstance(assembly.GetType(metadata.AdapterClassName, throwOnError: true)!, item);
        var adapter = Assert.IsAssignableFrom<IIndexedItem>(instance);
        adapter[2] = "two";

        Assert.Equal("one", adapter[1]);
        Assert.Equal("two", indexedValues[2]);
    }

    private sealed class SetIndexCommand(Dictionary<int, string> values, int index, string value) : ICommand
    {
        public void Execute() => values[index] = value;
    }
}
