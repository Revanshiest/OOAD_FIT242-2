namespace Game.AdapterGenerator;

public sealed class AdapterSourceTemplates
{
    public string ConstructorParameters { get; init; } = "IDictionary<string, object> item";
    public string TargetArgument { get; init; } = "item";

    public Func<(string ClassName, string ConstructorParameters, string InterfaceName), string> ClassDeclaration { get; init; } =
        static declaration => $"public sealed class {declaration.ClassName}({declaration.ConstructorParameters}) : {declaration.InterfaceName}";

    public Func<(string TypeName, string DependencyKey, string Arguments), string> PropertyGetter { get; init; } =
        static getter => $"get => Ioc.Resolve<{getter.TypeName}>(\"{getter.DependencyKey}\", {getter.Arguments});";

    public Func<(string DependencyKey, string Arguments), string> PropertySetter { get; init; } =
        static setter => $"set => Ioc.Resolve<ICommand>(\"{setter.DependencyKey}\", {setter.Arguments}, value).Execute();";

    public Func<(string TypeName, string DependencyKey, string Arguments), string> ReturningMethodBody { get; init; } =
        static method => $"return Ioc.Resolve<{method.TypeName}>(\"{method.DependencyKey}\", {method.Arguments});";

    public Func<(string DependencyKey, string Arguments), string> VoidMethodBody { get; init; } =
        static method => $"Ioc.Resolve<ICommand>(\"{method.DependencyKey}\", {method.Arguments}).Execute();";
}
