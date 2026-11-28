using System.Globalization;
using GameServer.Endpoint;
using GameServer.Lifecycle;
using GameServer.Resharding;
using GameServer.Routing;
using GameServer.Scaling;
using GameServer.Workers;

const int defaultPort = 8080;
const int defaultWorkerCount = 2;
const string defaultCheckpointPath = "game-checkpoint.json";
const string signingSecretVariable = "GAME_SERVER_SIGNING_SECRET";

var signingSecret = Environment.GetEnvironmentVariable(signingSecretVariable);
if (string.IsNullOrWhiteSpace(signingSecret))
{
    Console.Error.WriteLine($"Missing environment variable {signingSecretVariable}.");
    return 2;
}

if (args.Length > 3
    || !int.TryParse(args.ElementAtOrDefault(0) ?? defaultPort.ToString(CultureInfo.InvariantCulture), out var port)
    || port is < 1 or > 65535
    || !int.TryParse(args.ElementAtOrDefault(1) ?? defaultWorkerCount.ToString(CultureInfo.InvariantCulture), out var workerCount)
    || workerCount < 1)
{
    Console.Error.WriteLine("Usage: Game.ServerHost [port] [worker-count] [checkpoint-file]");
    return 2;
}

var timeProvider = TimeProvider.System;
var settings = GameWorkerSettings.CreateDefault();
var codec = new JsonServerSnapshotCodec();
var checkpoint = new FileGameCheckpoint(args.ElementAtOrDefault(2) ?? defaultCheckpointPath, codec);
var snapshotStore = new InMemorySnapshotStore();
var routes = new ReshardingTable(workerCount);
var router = new PrimaryRouter(routes);
var workerPool = new WorkerPool(settings, timeProvider, new ReshardingRouteCleanupTerminationObserver(routes),
    new JsonServerCommandDeserializer(timeProvider), new DefaultGameFactory(), codec, new BackupTransitThread(), snapshotStore);
var endpoint = new Endpoint(new HmacMessageAuthenticator(signingSecret, timeProvider), new InboundMessageParser(),
    router, new CommandRateLimiter(settings.RateLimitBucketCapacity, settings.RateLimitTokensPerSecond), timeProvider);
var lifecycle = new ServerShutdownCoordinator(workerPool, snapshotStore, timeProvider, TimeSpan.FromSeconds(10), endpoint);
using var listener = new HttpListenerEndpointAdapter(endpoint, port);
var shutdownRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
ConsoleCancelEventHandler requestShutdown = (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    shutdownRequested.TrySetResult();
};

Console.CancelKeyPress += requestShutdown;
try
{
    workerPool.AttachRouter(router);
    workerPool.StartRestoredWorkers(workerCount, checkpoint.Load());
    listener.Start();
    Console.WriteLine($"Server listening on http://127.0.0.1:{port}/ with {workerCount} workers.");
    await shutdownRequested.Task;

    var stopped = lifecycle.SoftStop();
    if (!stopped.CompletedGracefully)
    {
        Console.Error.WriteLine("Shutdown deadline exceeded. The previous checkpoint was preserved.");
        return 1;
    }

    checkpoint.Save(snapshotStore.LoadAll());
    Console.WriteLine($"Saved {stopped.SavedSnapshotCount} game snapshots.");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Server operation failed: {exception.Message}");
    return 1;
}
finally
{
    Console.CancelKeyPress -= requestShutdown;
    workerPool.StopAll();
}
