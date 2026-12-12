using Game.AdapterGenerator;
using Game.Commands;
using Game.IoC;
using Moq;

namespace Game.Tests;

public sealed class RepairGameRuleTests
{
    [Fact]
    public void Execute_ForwardsTheRepairAmountAndMovesThroughTheExistingDependency()
    {
        using var scope = IoCTestScope.Initialize();

        var sourceAssemblies = new[] { typeof(RepairCommand).Assembly, typeof(MoveCommand).Assembly };
        new RegisterIoCDependencyAdapterGenerator(sourceAssemblies).Execute();
        new RegisterIoCDependencyMacroCommand().Execute();
        var commandMetadata = new CommandScanner().Scan(sourceAssemblies).ToDictionary(metadata => metadata.CommandType);
        var repairMetadata = commandMetadata[typeof(RepairCommand)];
        var moveMetadata = commandMetadata[typeof(MoveCommand)];

        var repairOperation = new Mock<ICommand>();
        var requests = new List<object[]>();
        PropertyBagRegistrations.Register($"{nameof(IRepairable)}.{nameof(IRepairable.Repair)}", arguments =>
        {
            requests.Add(arguments);
            return repairOperation.Object;
        });
        PropertyBagRegistrations.RegisterReadable(nameof(IMovingObject.Position));
        PropertyBagRegistrations.RegisterWritable(nameof(IMovingObject.Position));
        PropertyBagRegistrations.RegisterReadable(nameof(IMovingObject.Speed));
        PropertyBagRegistrations.Register("Adapters.IMovingObject", arguments =>
            Ioc.Resolve<IMovingObject>(moveMetadata.AdapterDependencyKey, arguments));
        new RegisterIoCDependencyMoveCommand().Execute();

        var repairConstructor = typeof(RepairCommand).GetConstructors()
            .Single(constructor => constructor.GetParameters().Length == 2);
        new IoCDependencyRegistrar().RegisterCommand(["Commands.Repair", "Commands.Repair.ByAmount"], repairConstructor,
            arguments =>
            [
                Ioc.Resolve<IRepairable>(repairMetadata.AdapterDependencyKey, PropertyBagRegistrations.GetTarget(arguments)),
                StrategyArguments.Get<int>(arguments, 1)
            ]);
        new GameRuleRegistrar().RegisterRules(new Dictionary<string, IReadOnlyList<string>>
        {
            ["Rules.Recover"] = ["Commands.Repair.ByAmount", "Commands.Move"]
        });
        var target = new Dictionary<string, object>
        {
            [nameof(IMovingObject.Position)] = new Vector([1, 2]),
            [nameof(IMovingObject.Speed)] = new Vector([3, 4])
        };

        Ioc.Resolve<ICommand>("Rules.Recover", target, 4).Execute();

        Assert.Equal(new Vector([4, 6]), target[nameof(IMovingObject.Position)]);

        Ioc.Resolve<ICommand>("Commands.Repair", target, 8).Execute();
        Ioc.Resolve<ICommand>(moveMetadata.CommandDependencyKey, target).Execute();

        Assert.Equal(new Vector([7, 10]), target[nameof(IMovingObject.Position)]);
        Assert.Equal(new object[] { 4, 8 }, requests.Select(request => request[1]));
        Assert.All(requests, request => Assert.Same(target, request[0]));
        repairOperation.Verify(command => command.Execute(), Times.Exactly(2));
    }

    [Fact]
    public void GenerateAndRegister_UsesConfiguredTemplatesForADifferentTargetRepresentation()
    {
        using var scope = IoCTestScope.Initialize();
        var sourceAssemblies = new[] { typeof(RepairCommand).Assembly };
        var scanner = new CommandScanner();
        var templates = new AdapterSourceTemplates
        {
            ConstructorParameters = "int[] hull",
            TargetArgument = "hull",
            PropertyGetter = static getter =>
                $"get => Ioc.Resolve<{getter.TypeName}>(\"Configured.{getter.DependencyKey}\", {getter.Arguments});"
        };
        var generator = new Game.AdapterGenerator.AdapterGenerator(scanner, new AdapterSourceBuilder(templates),
            new RoslynAdapterCompiler(), new IoCDependencyRegistrar(), sourceAssemblies);
        generator.GenerateAndRegister();

        var writeOperation = new Mock<ICommand>();
        var reads = new List<object[]>();
        var writes = new List<object[]>();
        PropertyBagRegistrations.Register($"Configured.Properties.{nameof(IRepairable.HullIntegrity)}", arguments =>
        {
            reads.Add(arguments);
            return 6;
        });
        PropertyBagRegistrations.Register($"Properties.{nameof(IRepairable.HullIntegrity)}.Set", arguments =>
        {
            writes.Add(arguments);
            return writeOperation.Object;
        });
        var metadata = scanner.Scan(sourceAssemblies).Single(command => command.CommandType == typeof(RepairCommand));
        int[] target = [5];
        var adapter = Ioc.Resolve<IRepairable>(metadata.AdapterDependencyKey, target);

        var integrity = adapter.HullIntegrity;
        adapter.HullIntegrity = 7;

        Assert.Equal(6, integrity);
        var read = Assert.Single(reads);
        Assert.Same(target, Assert.Single(read));
        var write = Assert.Single(writes);
        Assert.Same(target, write[0]);
        Assert.Equal(7, write[1]);
        writeOperation.Verify(command => command.Execute(), Times.Once);
    }
}
