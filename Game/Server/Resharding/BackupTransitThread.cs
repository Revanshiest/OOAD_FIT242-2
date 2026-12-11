using System.Collections.Concurrent;

namespace GameServer.Resharding;

using GameServer.Messaging;

public sealed class BackupTransitThread : ITransitOverflowSink, ITransitOverflowLifecycle, IDisposable
{
    public const int DefaultTransitQueueCapacity = 8192;
    private static readonly TimeSpan DeliveryRetryDelay = TimeSpan.FromMilliseconds(5);
    private readonly BlockingCollection<TransitEnvelope> _transitQueue;
    private readonly object _lifecycle = new();
    private TransitEnvelope? _pendingDelivery;
    private CancellationTokenSource? _stopSource;
    private Thread? _thread;
    private bool _disposed;

    public BackupTransitThread() : this(DefaultTransitQueueCapacity) { }

    public BackupTransitThread(int transitQueueCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(transitQueueCapacity);
        _transitQueue = new BlockingCollection<TransitEnvelope>(transitQueueCapacity);
    }

    public bool IsRunning
    {
        get
        {
            lock (_lifecycle)
            {
                return _thread is { IsAlive: true } && _stopSource is { IsCancellationRequested: false };
            }
        }
    }

    public void Overflow(InboundMessage message, IMessageQueueWriter<InboundMessage> targetWriter)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(targetWriter);

        lock (_lifecycle)
        {
            Start();
            if (!_transitQueue.TryAdd(new TransitEnvelope(message, targetWriter)))
            {
                throw new InvalidOperationException("The backup transit queue is full.");
            }
        }
    }

    public void Start()
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread is { IsAlive: true })
            {
                return;
            }

            _stopSource?.Dispose();
            _stopSource = new CancellationTokenSource();
            var cancellationToken = _stopSource.Token;
            _thread = new Thread(() => RunLoop(cancellationToken)) { IsBackground = true, Name = "backup-transit" };
            _thread.Start();
        }
    }

    public void Stop()
    {
        lock (_lifecycle)
        {
            _stopSource?.Cancel();
        }
    }

    void ITransitOverflowLifecycle.Stop()
    {
        Stop();
        Join();
    }

    public void Join()
    {
        Thread? thread;
        lock (_lifecycle)
        {
            thread = _thread;
        }

        thread?.Join();
        lock (_lifecycle)
        {
            if (ReferenceEquals(thread, _thread))
            {
                _stopSource?.Dispose();
                _stopSource = null;
                _thread = null;
            }
        }
    }

    public void Dispose()
    {
        lock (_lifecycle)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stopSource?.Cancel();
        }

        Join();
        _transitQueue.Dispose();
    }

    private void RunLoop(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                _pendingDelivery ??= _transitQueue.Take(cancellationToken);
                if (TryDeliver(_pendingDelivery))
                {
                    _pendingDelivery = null;
                }
                else
                {
                    cancellationToken.WaitHandle.WaitOne(DeliveryRetryDelay);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            global::Game.OperationFailures.Record("transit.run", exception);
        }
    }

    private static bool TryDeliver(TransitEnvelope envelope)
    {
        try
        {
            return envelope.TargetWriter.TryWrite(envelope.Message);
        }
        catch (Exception exception)
        {
            global::Game.OperationFailures.Record("transit.deliver", exception, envelope.Message.GameId);
            return false;
        }
    }
}
