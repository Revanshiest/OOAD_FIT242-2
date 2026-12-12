namespace GameServer.Workers;

using GameServer.Messaging;

public sealed class WorkerThreadHost : IWorkerThreadHost, IDisposable
{
    private static readonly TimeSpan WorkerIdlePollInterval = TimeSpan.FromMilliseconds(5);
    private readonly IGameWorker _worker;
    private readonly TimeProvider _timeProvider;
    private readonly object? _iocScope;
    private readonly CancellationTokenSource _stopSource = new();
    private readonly Thread _thread;
    private int _started;
    private int _disposed;
    private Exception? _lastUnhandledException;

    public event Action<Exception>? UnhandledExceptionOccurred;

    public WorkerThreadHost(
        int threadId,
        IGameWorker worker,
        INonBlockingMessageWriter<InboundMessage> messageWriter,
        TimeProvider timeProvider)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threadId);
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentNullException.ThrowIfNull(messageWriter);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _worker = worker;
        _timeProvider = timeProvider;
        _iocScope = GameExecutionScope.CaptureCurrent();
        ThreadId = threadId;
        MessageWriter = messageWriter;
        _thread = new Thread(RunLoop) { IsBackground = true, Name = $"worker-thread-{threadId}" };
    }

    public int ThreadId { get; }

    public INonBlockingMessageWriter<InboundMessage> MessageWriter { get; }

    public bool IsShutdownCompleted => _worker.IsShutdownCompleted;

    public Exception? LastUnhandledException => Volatile.Read(ref _lastUnhandledException);

    public bool IsRunning => _thread.IsAlive && !_stopSource.IsCancellationRequested;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.CompareExchange(ref _started, 1, 0) == 0)
        {
            _thread.Start();
        }
    }

    public void Stop()
    {
        if (!_stopSource.IsCancellationRequested)
        {
            _stopSource.Cancel();
        }
    }

    public void Join()
    {
        if (_thread.IsAlive)
        {
            _thread.Join();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Stop();
            Join();
            _stopSource.Dispose();
        }
    }

    private void RunLoop()
    {
        try
        {
            using var scope = GameExecutionScope.Enter(_iocScope);
            while (!_stopSource.IsCancellationRequested)
            {
                RunProtectedCycle();
            }
        }
        catch (Exception exception)
        {
            ReportFailure(exception);
        }
    }

    private void RunProtectedCycle()
    {
        try
        {
            var cycle = _worker.ExecuteCycle(_timeProvider.GetUtcNow());
            var performedWork = cycle.DispatchedCommandCount > 0 || cycle.RoutedMessageCount > 0;
            if (!performedWork || !_worker.HasReadyWork)
            {
                _worker.WaitForIncomingMessage(WorkerIdlePollInterval, _stopSource.Token);
            }
        }
        catch (OperationCanceledException) when (_stopSource.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ReportFailure(exception);
            _stopSource.Token.WaitHandle.WaitOne(WorkerIdlePollInterval);
        }
    }

    private void ReportFailure(Exception exception)
    {
        Volatile.Write(ref _lastUnhandledException, exception);
        global::Game.OperationFailures.Record("worker.cycle", exception, ThreadId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        global::Game.OperationFailures.Notify(UnhandledExceptionOccurred, observer => observer(exception));
    }
}
