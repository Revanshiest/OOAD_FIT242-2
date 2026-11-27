using System.Collections.Concurrent;

namespace GameServer.Resharding;

using GameServer.Messaging;

public sealed class BackupTransitThread : ITransitOverflowSink
{
    public const int DefaultTransitQueueCapacity = 8192;
    private const int DeliveryRetryDelayMilliseconds = 5;
    private readonly object _lifecycleGate = new();
    private TransitRun? _run;

    public BackupTransitThread()
        : this(DefaultTransitQueueCapacity)
    {
    }

    public BackupTransitThread(int transitQueueCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(transitQueueCapacity);
    }

    public bool IsRunning => Volatile.Read(ref _run) is { IsStopping: false };

    public void Overflow(InboundMessage message, IMessageQueueWriter<InboundMessage> targetWriter)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(targetWriter);

        lock (_lifecycleGate)
        {
            _run ??= new TransitRun();
            if (_run.IsStopping)
            {
                throw new InvalidOperationException("The backup transit thread is stopping.");
            }

            _run.Enqueue(new TransitEnvelope(message, targetWriter));
        }
    }

    public void Start()
    {
        lock (_lifecycleGate)
        {
            if (_run is null || _run.IsStopping)
            {
                _run = new TransitRun();
            }
        }
    }

    public void Stop()
    {
        lock (_lifecycleGate)
        {
            _run?.Stop();
        }
    }

    public void Join() => Volatile.Read(ref _run)?.Join();

    private sealed class TransitRun
    {
        private readonly ConcurrentQueue<TransitEnvelope> _queue = new();
        private readonly AutoResetEvent _hasWork = new(false);
        private readonly CancellationTokenSource _stop = new();
        private readonly Thread _thread;

        public TransitRun()
        {
            _thread = new Thread(RunLoop) { IsBackground = true, Name = "backup-transit" };
            _thread.Start();
        }

        public bool IsStopping => _stop.IsCancellationRequested;

        public void Enqueue(TransitEnvelope envelope)
        {
            _queue.Enqueue(envelope);
            _hasWork.Set();
        }

        public void Stop() => _stop.Cancel();

        public void Join() => _thread.Join();

        private void RunLoop()
        {
            var waitHandles = new WaitHandle[] { _hasWork, _stop.Token.WaitHandle };
            while (!IsStopping)
            {
                if (!_queue.TryDequeue(out var envelope))
                {
                    WaitHandle.WaitAny(waitHandles);
                    continue;
                }

                while (!IsStopping && !envelope.TargetWriter.TryWrite(envelope.Message))
                {
                    _stop.Token.WaitHandle.WaitOne(DeliveryRetryDelayMilliseconds);
                }
            }
        }
    }
}
