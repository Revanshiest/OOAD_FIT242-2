using Game.AdapterGenerator;
using Game.IoC;
using Moq;

namespace Game.Tests;

public sealed class LegacyRepairAdapterTests
{
    [Fact]
    public void GenerateAndRegister_DiscoversRepairAndForwardsAdapterCalls()
    {
        using var scope = IoCTestScope.Initialize();

        var sourceAssemblies = new[] { typeof(RepairCommand).Assembly };
        new RegisterIoCDependencyAdapterGenerator(sourceAssemblies).Execute();
        var repairMetadata = new CommandScanner().Scan(sourceAssemblies)
            .Single(metadata => metadata.CommandType == typeof(RepairCommand));

        var repairOperation = new Mock<ICommand>();
        var requests = new List<object[]>();
        PropertyBagRegistrations.Register($"{nameof(IRepairable)}.{nameof(IRepairable.Repair)}", arguments =>
        {
            requests.Add(arguments);
            return repairOperation.Object;
        });
        PropertyBagRegistrations.Register($"{nameof(IRepairable)}.{nameof(IHullStatus.GetMaximumHullIntegrity)}", _ => 10);
        var target = new Dictionary<string, object>();

        var repair = Ioc.Resolve<ICommand>(repairMetadata.CommandDependencyKey, target);
        repair.Execute();
        var adapter = Ioc.Resolve<IRepairable>(repairMetadata.AdapterDependencyKey, target);
        var maximumIntegrity = adapter.GetMaximumHullIntegrity();

        Assert.IsType<RepairCommand>(repair);
        var request = Assert.Single(requests);
        Assert.Same(target, request[0]);
        Assert.Equal(1, request[1]);
        Assert.Equal(10, maximumIntegrity);
        repairOperation.Verify(command => command.Execute(), Times.Once);
    }
}
