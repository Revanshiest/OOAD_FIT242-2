using System.Reflection;

namespace Game.AdapterGenerator;

public sealed class CommandScanner : ICommandScanner
{
    public IReadOnlyList<CommandMetadata> Scan(IEnumerable<Assembly> assemblies)
    {
        return assemblies
            .SelectMany(GetExportedTypes)
            .Where(IsCommandCandidate)
            .Select(FindCommandMetadata)
            .OfType<CommandMetadata>()
            .ToList();
    }

    private static Type[] GetExportedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>().ToArray();
        }
    }

    private static bool IsCommandCandidate(Type type)
    {
        return type.IsClass
            && !type.IsAbstract
            && type.Name.EndsWith("Command")
            && typeof(ICommand).IsAssignableFrom(type);
    }

    private static CommandMetadata? FindCommandMetadata(Type commandType) =>
        commandType.GetConstructors()
            .Select(constructor => (Constructor: constructor, Parameters: constructor.GetParameters()))
            .Where(candidate => candidate.Parameters is [var parameter] && parameter.ParameterType.IsInterface)
            .Select(candidate => new CommandMetadata(commandType, candidate.Parameters[0].ParameterType, candidate.Constructor))
            .FirstOrDefault();
}
