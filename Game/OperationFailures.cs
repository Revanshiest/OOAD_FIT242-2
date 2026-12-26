namespace Game;

using System.Diagnostics;

internal static class OperationFailures
{
    public static void Record(string operation, Exception exception, string? identifier = null) =>
        Trace.TraceError("operation={0} id={1} exception={2}",
            operation, identifier, exception.GetType().FullName);

    public static void Notify<TObserver>(TObserver? observers, Action<TObserver> notify)
        where TObserver : Delegate
    {
        if (observers is null) return;
        Array.ForEach(observers.GetInvocationList(), observer =>
        {
            try
            {
                notify((TObserver)observer);
            }
            catch (Exception exception)
            {
                Record("observer.notify", exception);
            }
        });
    }
}
