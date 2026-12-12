using System.Linq.Expressions;
using System.Reflection;

namespace Game.AdapterGenerator;

public sealed class IoCDependencyRegistrar : IDependencyRegistrar
{
    public void RegisterAdapter(CommandMetadata metadata, Type adapterType)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(adapterType);

        var adapterConstructor = GetSingleConstructor(adapterType);
        var adapterFactory = CompileConstructorFactory(adapterConstructor);
        RegisterFactory(metadata.AdapterDependencyKey, adapterFactory);
    }

    public void RegisterCommand(CommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        RegisterCommand([metadata.CommandDependencyKey], metadata.Constructor,
            arguments => [Ioc.Resolve<object>(metadata.AdapterDependencyKey, arguments[0])]);
    }

    public void RegisterCommand(
        IReadOnlyCollection<string> dependencyKeys,
        ConstructorInfo constructor,
        Func<object[], object[]> bindArguments)
    {
        ArgumentNullException.ThrowIfNull(dependencyKeys);
        ArgumentNullException.ThrowIfNull(constructor);
        ArgumentNullException.ThrowIfNull(bindArguments);
        ArgumentOutOfRangeException.ThrowIfZero(dependencyKeys.Count, nameof(dependencyKeys));

        if (!typeof(ICommand).IsAssignableFrom(constructor.DeclaringType))
        {
            throw new ArgumentException("Constructor must create a command.", nameof(constructor));
        }

        var keys = dependencyKeys.Distinct(StringComparer.Ordinal).ToArray();
        Array.ForEach(keys, key => ArgumentException.ThrowIfNullOrWhiteSpace(key, nameof(dependencyKeys)));

        var commandFactory = CompileConstructorFactory(constructor);
        var parameterCount = constructor.GetParameters().Length;
        Func<object[], object> strategy = arguments =>
        {
            var constructorArguments = bindArguments(arguments);
            if (constructorArguments is null || constructorArguments.Length != parameterCount)
            {
                throw new ArgumentException($"Command constructor expects {parameterCount} arguments.", nameof(arguments));
            }

            return commandFactory(constructorArguments);
        };

        foreach (var key in keys)
        {
            RegisterFactory(key, strategy);
        }
    }

    private static void RegisterFactory(string key, Func<object[], object> factory) =>
        Ioc.Resolve<ICommand>("IoC.Register", key, factory).Execute();

    private static ConstructorInfo GetSingleConstructor(Type type)
    {
        var constructors = type.GetConstructors();

        return constructors.Length == 1
            ? constructors[0]
            : throw new InvalidOperationException($"Type '{type.FullName}' must have exactly one public constructor, found {constructors.Length}.");
    }

    private static Func<object[], object> CompileConstructorFactory(ConstructorInfo constructor)
    {
        var parameters = constructor.GetParameters();
        var argsParameter = Expression.Parameter(typeof(object[]), "args");

        var constructorArguments = parameters
            .Select((parameter, index) => Expression.Convert(
                Expression.ArrayIndex(argsParameter, Expression.Constant(index)),
                parameter.ParameterType))
            .ToArray();

        var newExpression = Expression.New(constructor, constructorArguments);
        var castToObject = Expression.Convert(newExpression, typeof(object));

        var lambda = Expression.Lambda<Func<object[], object>>(castToObject, argsParameter);

        return lambda.Compile();
    }
}
