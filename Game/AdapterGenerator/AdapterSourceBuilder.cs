namespace Game.AdapterGenerator;

public sealed class AdapterSourceBuilder : IAdapterSourceBuilder
{
    private readonly AdapterSourceTemplates templates;

    public AdapterSourceBuilder() : this(new AdapterSourceTemplates())
    {
    }

    public AdapterSourceBuilder(AdapterSourceTemplates templates)
    {
        this.templates = templates ?? throw new ArgumentNullException(nameof(templates));
    }

    public string BuildAdapterSource(CommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var description = AdapterInterfaceDescription.Read(metadata.InterfaceType);
        var classDeclaration = templates.ClassDeclaration((metadata.AdapterClassName, templates.ConstructorParameters, description.InterfaceName));
        var sourceLines = description.ImportedNamespaces
            .Select(namespaceName => $"using {namespaceName};")
            .Append(string.Empty)
            .Append(classDeclaration)
            .Append("{")
            .Concat(description.Properties.SelectMany(BuildPropertyLines))
            .Concat(description.Methods.SelectMany(BuildMethodLines))
            .Append("}");

        return string.Join(Environment.NewLine, sourceLines);
    }

    private IEnumerable<string> BuildPropertyLines(AdapterInterfaceDescription.Property property)
    {
        var arguments = FormatAdapterArguments(property.Arguments);
        yield return string.Empty;
        yield return $"    public {property.TypeName} {property.Declaration}";
        yield return "    {";

        if (property.GetterKey is { } getterKey)
        {
            var getter = templates.PropertyGetter((property.TypeName, getterKey, arguments));
            yield return $"        {getter}";
        }

        if (property.SetterKey is { } setterKey)
        {
            var setter = templates.PropertySetter((setterKey, arguments));
            yield return $"        {setter}";
        }

        yield return "    }";
    }

    private IEnumerable<string> BuildMethodLines(AdapterInterfaceDescription.Method method)
    {
        var arguments = FormatAdapterArguments(method.Arguments);
        var methodBody = method.ReturnsValue
            ? templates.ReturningMethodBody((method.TypeName, method.DependencyKey, arguments))
            : templates.VoidMethodBody((method.DependencyKey, arguments));

        yield return string.Empty;
        yield return $"    public {method.TypeName} {method.Declaration}";
        yield return "    {";
        yield return $"        {methodBody}";
        yield return "    }";
    }

    private string FormatAdapterArguments(string arguments) => arguments.Length == 0
        ? templates.TargetArgument
        : $"{templates.TargetArgument}, {arguments}";
}
