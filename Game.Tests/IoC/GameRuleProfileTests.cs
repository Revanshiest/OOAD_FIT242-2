using Game.AdapterGenerator;
using Game.Commands;
using Game.IoC;
using Moq;

namespace Game.Tests;

public sealed class GameRuleProfileTests
{
    private const string MoveRule = "Rules.Move";
    private const string ShootRule = "Rules.Shoot";
    private const string CheckFuelStep = "TestSteps.CheckFuel";
    private const string ConsumeFuelStep = "TestSteps.ConsumeFuel";
    private const string CheckAmmoStep = "TestSteps.CheckAmmo";
    private const string ConsumeAmmoStep = "TestSteps.ConsumeAmmo";
    private const string RecordShotStep = "TestSteps.RecordShot";
    private const string Fuel = "Fuel";
    private const string Ammo = "Ammo";
    private const string ShotsFired = "ShotsFired";

    [Fact]
    public void Execute_ConsumesFuelAndAmmunitionWithStandardRules()
    {
        using var scope = IoCTestScope.Initialize();
        var moveCommandKey = RegisterCommandFactories();
        new GameRuleRegistrar().RegisterRules(CreateStandardRules(moveCommandKey));
        var target = CreateTarget(fuel: 2, ammo: 2);

        Ioc.Resolve<ICommand>(MoveRule, target).Execute();
        Ioc.Resolve<ICommand>(ShootRule, target).Execute();

        Assert.Equal(new Vector([3, 5]), target[nameof(IMovingObject.Position)]);
        Assert.Equal(1, target[Fuel]);
        Assert.Equal(1, target[ShotsFired]);
        Assert.Equal(1, target[Ammo]);
    }

    [Theory]
    [InlineData(MoveRule)]
    [InlineData(ShootRule)]
    public void Execute_RejectsAnActionBeforeItChangesAnObjectWhenAResourceIsEmpty(string rule)
    {
        using var scope = IoCTestScope.Initialize();
        var moveCommandKey = RegisterCommandFactories();
        new GameRuleRegistrar().RegisterRules(CreateStandardRules(moveCommandKey));
        var target = CreateTarget(fuel: 0, ammo: 0);
        var command = Ioc.Resolve<ICommand>(rule, target);

        Assert.Throws<InvalidOperationException>(command.Execute);

        Assert.Equal(new Vector([1, 2]), target[nameof(IMovingObject.Position)]);
        Assert.Equal(0, target[Fuel]);
        Assert.Equal(0, target[ShotsFired]);
        Assert.Equal(0, target[Ammo]);
    }

    [Fact]
    public void Execute_UsesIndependentResourceRulesInSiblingGameScopes()
    {
        using var parentScope = IoCTestScope.Initialize();
        var moveCommandKey = RegisterCommandFactories();
        var firstTarget = CreateTarget(fuel: 0, ammo: 2);
        var secondTarget = CreateTarget(fuel: 2, ammo: 0);

        using (IoCTestScope.Initialize())
        {
            var rules = CreateStandardRules(moveCommandKey);
            rules[MoveRule] = [moveCommandKey];
            new GameRuleRegistrar().RegisterRules(rules);
            Ioc.Resolve<ICommand>(MoveRule, firstTarget).Execute();
            Ioc.Resolve<ICommand>(ShootRule, firstTarget).Execute();
        }

        using (IoCTestScope.Initialize())
        {
            var rules = CreateStandardRules(moveCommandKey);
            rules[ShootRule] = [RecordShotStep];
            new GameRuleRegistrar().RegisterRules(rules);
            Ioc.Resolve<ICommand>(MoveRule, secondTarget).Execute();
            Ioc.Resolve<ICommand>(ShootRule, secondTarget).Execute();
        }

        Assert.Equal(new Vector([3, 5]), firstTarget[nameof(IMovingObject.Position)]);
        Assert.Equal(0, firstTarget[Fuel]);
        Assert.Equal(1, firstTarget[ShotsFired]);
        Assert.Equal(1, firstTarget[Ammo]);
        Assert.Equal(new Vector([3, 5]), secondTarget[nameof(IMovingObject.Position)]);
        Assert.Equal(1, secondTarget[Fuel]);
        Assert.Equal(1, secondTarget[ShotsFired]);
        Assert.Equal(0, secondTarget[Ammo]);
    }

    private static string RegisterCommandFactories()
    {
        var sourceAssemblies = new[] { typeof(MoveCommand).Assembly };
        new RegisterIoCDependencyAdapterGenerator(sourceAssemblies).Execute();
        new RegisterIoCDependencyMacroCommand().Execute();
        PropertyBagRegistrations.RegisterReadable(nameof(IMovingObject.Position));
        PropertyBagRegistrations.RegisterWritable(nameof(IMovingObject.Position));
        PropertyBagRegistrations.RegisterReadable(nameof(IMovingObject.Speed));
        RegisterResourceSteps(Fuel, CheckFuelStep, ConsumeFuelStep);
        RegisterResourceSteps(Ammo, CheckAmmoStep, ConsumeAmmoStep);
        RegisterStep(RecordShotStep, target => target[ShotsFired] = (int)target[ShotsFired] + 1);

        return new CommandScanner().Scan(sourceAssemblies)
            .Single(metadata => metadata.CommandType == typeof(MoveCommand)).CommandDependencyKey;
    }

    private static void RegisterResourceSteps(string resource, string checkStep, string consumeStep)
    {
        RegisterStep(checkStep, target =>
        {
            if ((int)target[resource] <= 0)
            {
                throw new InvalidOperationException($"Insufficient resource: property={resource}.");
            }
        });
        RegisterStep(consumeStep, target => target[resource] = (int)target[resource] - 1);
    }

    private static void RegisterStep(string commandKey, Action<IDictionary<string, object>> execute)
    {
        PropertyBagRegistrations.Register(commandKey, arguments =>
        {
            var target = PropertyBagRegistrations.GetTarget(arguments);
            var command = new Mock<ICommand>();
            command.Setup(step => step.Execute()).Callback(() => execute(target));
            return command.Object;
        });
    }

    private static Dictionary<string, IReadOnlyList<string>> CreateStandardRules(string moveCommandKey) =>
        new(StringComparer.Ordinal)
        {
            [MoveRule] = [CheckFuelStep, moveCommandKey, ConsumeFuelStep],
            [ShootRule] = [CheckAmmoStep, RecordShotStep, ConsumeAmmoStep]
        };

    private static Dictionary<string, object> CreateTarget(int fuel, int ammo) => new()
    {
        [nameof(IMovingObject.Position)] = new Vector([1, 2]),
        [nameof(IMovingObject.Speed)] = new Vector([2, 3]),
        [Fuel] = fuel,
        [Ammo] = ammo,
        [ShotsFired] = 0
    };
}
