using System.Collections.Immutable;
using System.Reflection;

namespace Game.AdapterGenerator;

internal sealed class AdapterInterfaceDescription
{
    public required string InterfaceName { get; init; }
    public required ImmutableArray<string> ImportedNamespaces { get; init; }
    public required ImmutableArray<Property> Properties { get; init; }
    public required ImmutableArray<Method> Methods { get; init; }

    public static AdapterInterfaceDescription Read(Type interfaceType)
    {
        var properties = CollectInterfaceMembers(interfaceType, type => type.GetProperties(),
            property => GetMemberSignature(property.Name, property.GetIndexParameters()));
        var methods = CollectInterfaceMembers(interfaceType, type => type.GetMethods().Where(method => !method.IsSpecialName),
            method => GetMemberSignature(method.Name, method.GetParameters()));

        return new AdapterInterfaceDescription
        {
            InterfaceName = GetFullTypeName(interfaceType),
            ImportedNamespaces = CollectImportedNamespaces(interfaceType, properties, methods),
            Properties = properties.Select(DescribeProperty).ToImmutableArray(),
            Methods = methods.Select(method => DescribeMethod(interfaceType, method)).ToImmutableArray()
        };
    }

    private static Property DescribeProperty(PropertyInfo property)
    {
        var indices = property.GetIndexParameters();
        var declaration = indices.Length == 0 ? property.Name : $"this[{FormatParameterDefinitions(indices)}]";
        var key = $"Properties.{property.Name}";

        return new Property(GetFullTypeName(property.PropertyType), declaration, FormatArguments(indices))
        {
            GetterKey = property.CanRead ? key : null,
            SetterKey = property.CanWrite ? $"{key}.Set" : null
        };
    }

    private static Method DescribeMethod(Type interfaceType, MethodInfo method)
    {
        var parameters = method.GetParameters();
        var declaration = $"{method.Name}({FormatParameterDefinitions(parameters)})";

        return new Method(GetFullTypeName(method.ReturnType), declaration, $"{interfaceType.Name}.{method.Name}")
        {
            Arguments = FormatArguments(parameters),
            ReturnsValue = method.ReturnType != typeof(void)
        };
    }

    private static string FormatParameterDefinitions(IEnumerable<ParameterInfo> parameters) =>
        string.Join(", ", parameters.Select(parameter => $"{GetFullTypeName(parameter.ParameterType)} {parameter.Name}"));

    private static string FormatArguments(IEnumerable<ParameterInfo> parameters) =>
        string.Join(", ", parameters.Select(parameter => parameter.Name));

    private static (string Name, string ParameterTypes) GetMemberSignature(string name, IEnumerable<ParameterInfo> parameters) =>
        (name, string.Join(",", parameters.Select(parameter => parameter.ParameterType.FullName)));

    private static ImmutableArray<string> CollectImportedNamespaces(
        Type interfaceType,
        IEnumerable<PropertyInfo> properties,
        IEnumerable<MethodInfo> methods)
    {
        var propertyTypes = properties.SelectMany(property => property.GetIndexParameters()
            .Select(parameter => parameter.ParameterType).Prepend(property.PropertyType));
        var methodTypes = methods.SelectMany(method => method.GetParameters()
            .Select(parameter => parameter.ParameterType).Prepend(method.ReturnType));
        var referencedNamespaces = propertyTypes.Concat(methodTypes).Prepend(interfaceType).SelectMany(GetTypeNamespaces);

        return new[] { "App", "System.Collections.Generic" }
            .Concat(referencedNamespaces)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToImmutableArray();
    }

    private static IEnumerable<string> GetTypeNamespaces(Type type) =>
        new[] { type.Namespace }.OfType<string>()
            .Concat(type.GetGenericArguments().SelectMany(GetTypeNamespaces));

    private static T[] CollectInterfaceMembers<T, TKey>(
        Type interfaceType,
        Func<Type, IEnumerable<T>> memberSelector,
        Func<T, TKey> deduplicationKey) =>
        interfaceType.GetInterfaces()
            .Prepend(interfaceType)
            .SelectMany(memberSelector)
            .GroupBy(deduplicationKey)
            .Select(group => group.First())
            .ToArray();

    private static string GetFullTypeName(Type type) =>
        type == typeof(void) ? "void"
            : type.IsGenericType ? FormatGenericTypeName(type)
            : (type.FullName ?? type.Name).Replace('+', '.');

    private static string FormatGenericTypeName(Type type)
    {
        var genericDefinition = type.GetGenericTypeDefinition();
        var baseName = (genericDefinition.FullName ?? genericDefinition.Name).Split('`')[0];
        var genericArguments = string.Join(", ", type.GetGenericArguments().Select(GetFullTypeName));

        return $"{baseName}<{genericArguments}>";
    }

    internal sealed record Property(string TypeName, string Declaration, string Arguments)
    {
        public string? GetterKey { get; init; }
        public string? SetterKey { get; init; }
    }

    internal sealed record Method(string TypeName, string Declaration, string DependencyKey)
    {
        public required string Arguments { get; init; }
        public required bool ReturnsValue { get; init; }
    }
}
