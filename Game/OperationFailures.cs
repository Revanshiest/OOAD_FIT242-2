namespace Game;

using System.Diagnostics;

internal static class OperationFailures
{
    public static void Record(string operation, Exception exception, string? identifier = null) =>
        Trace.TraceError("operation={0} id={1} exception={2} detail={3}",
            operation, identifier, exception.GetType().FullName, exception.Message);

    public static void Notify<TObserver>(TObserver? observers, Action<TObserver> notify)
        where TObserver : Delegate
    {
        foreach (var observer in Delegate.EnumerateInvocationList(observers))
        {
            try
            {
                notify(observer);
            }
            catch (Exception exception)
            {
                Record("observer.notify", exception);
            }
        }
    }
}
