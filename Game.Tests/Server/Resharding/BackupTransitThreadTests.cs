using GameServer.Messaging;
using GameServer.Resharding;
using Game.Tests.Server.Messaging;

namespace Game.Tests.Server.Resharding;

public class BackupTransitThreadTests
{
    [Fact]
    public async Task Stop_TerminatesBackupThread_WhenTargetQueueIsFull()
    {
        var targetQueue = new BoundedMessageQueue<InboundMessage>(1);
        var message = new InboundMessage(0, "game-1", "token", "Move", "{}");
        Assert.True(targetQueue.TryWrite(message));
        using var backup = new BackupTransitThread();
        backup.Overflow(message, targetQueue);
        backup.Stop();

        var joinTask = Task.Run(backup.Join);
        var completed = await Task.WhenAny(joinTask, Task.Delay(2000));
        if (completed != joinTask)
        {
            targetQueue.DrainAllAvailable();
            await joinTask;
        }

        Assert.Same(joinTask, completed);
    }

    [Fact]
    public void Restart_DeliversMessagePendingWhenWorkerStopped()
    {
        using var backup = new BackupTransitThread(1);
        var queue = new BoundedMessageQueue<InboundMessage>(1);
        var first = new InboundMessage(0, "game-1", "token", "Move", "{}");
        var second = first with { MessageId = "pending" };
        Assert.True(queue.TryWrite(first));

        backup.Overflow(second, queue);
        backup.Stop();
        backup.Join();

        Assert.Equal(first, Assert.Single(queue.DrainAllAvailable()));
        backup.Start();
        Assert.True(ConditionWaiter.WaitUntil(() => queue.PendingCount == 1));
        Assert.Equal(second, Assert.Single(queue.DrainAllAvailable()));
    }

    [Fact]
    public void StartedBackupThread_PushesTransitEnvelopesIntoTargetWriters()
    {
        var firstTargetWriter = new RecordingMessageWriter();
        var secondTargetWriter = new RecordingMessageWriter();
        using var backupTransitThread = new BackupTransitThread();

        backupTransitThread.Start();
        backupTransitThread.Overflow(new InboundMessage(0, "game-1", "token", "Move", "{}"), firstTargetWriter);
        backupTransitThread.Overflow(new InboundMessage(1, "game-2", "token", "Move", "{}"), secondTargetWriter);

        var allMessagesDelivered = ConditionWaiter.WaitUntil(() =>
            firstTargetWriter.WrittenMessages.Count == 1 && secondTargetWriter.WrittenMessages.Count == 1);

        backupTransitThread.Stop();
        backupTransitThread.Join();

        Assert.True(allMessagesDelivered);
        Assert.Equal("game-1", firstTargetWriter.WrittenMessages[0].GameId);
        Assert.Equal("game-2", secondTargetWriter.WrittenMessages[0].GameId);
    }

    [Fact]
    public void Stop_TerminatesIdleBackupThread()
    {
        using var backupTransitThread = new BackupTransitThread();
        backupTransitThread.Start();

        backupTransitThread.Stop();
        backupTransitThread.Join();

        Assert.False(backupTransitThread.IsRunning);
    }

    [Fact]
    public void BackupTransitThread_AutoStartsOnOverflow_AndDeliversEnvelope()
    {
        using var backupThread = new BackupTransitThread(16);
        Assert.False(backupThread.IsRunning);

        var targetQueue = new BoundedMessageQueue<InboundMessage>(16);
        var message = new InboundMessage(0, "game-backup", "token", "Move", "{}");

        backupThread.Overflow(message, targetQueue);

        Assert.True(backupThread.IsRunning);

        var delivered = ConditionWaiter.WaitUntil(() => targetQueue.PendingCount > 0);
        Assert.True(delivered);

        var readMessage = targetQueue.ReadBlocking(CancellationToken.None);
        Assert.Equal("game-backup", readMessage.GameId);

        backupThread.Stop();
        backupThread.Join();
        Assert.False(backupThread.IsRunning);
    }
}
