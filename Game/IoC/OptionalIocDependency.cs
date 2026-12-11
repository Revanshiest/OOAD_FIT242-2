namespace Game.IoC;

internal static class OptionalIocDependency
{
    internal static T? Resolve<T>(string dependency, params object[] arguments) where T : class
    {
        try
        {
            return Ioc.Resolve<T>(dependency, arguments);
        }
        catch (Exception exception) when (IsMissingDependency(exception))
        {
            return null;
        }
    }

    private static bool IsMissingDependency(Exception exception)
    {
        // The resolver DLLs report a lookup miss with these messages and do not expose a distinct exception type.
        return (exception.GetType() == typeof(ArgumentException) && exception.Message == "Dependency {dependency} is not found.")
            || (exception.GetType() == typeof(Exception) && exception.Message == "The root scope has no a parent scope.");
    }
}
