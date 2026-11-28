namespace Game.Tests.Server.Load;

using System.Diagnostics;
using GameServer.Endpoint;
using GameServer.Messaging;
using GameServer.Scaling;
using GameServer.Workers;
using Game.Tests.Server.Resharding;

public static class ServerLoadTestHarness
{
    public const int GameCount = 100;
    public const int ProducerCount = 4;
    public const int MessagesPerProducer = 5000;
    public const int ProcessingCompletionTimeoutMilliseconds = 60000;
    private const int MessageAcceptRetryTimeoutMilliseconds = 5000;

    public static GameWorkerSettings CreateLoadTestSettings()
    {
        return new GameWorkerSettings(
            64,
            4096,
            4096,
            TimeSpan.FromMinutes(5),
            1000000,
            1000000);
    }

    public static async Task<LoadRunResult> RunLoadAsync(
        Func<int, Endpoint> endpointFactory,
        CountingServerCommandDeserializer countingDeserializer,
        WorkerPool workerPool)
    {
        const int configurationsWorkerLimit = 2;
        try
        {
            foreach (var gameNumber in Enumerable.Range(0, GameCount))
            {
                var routingKey = gameNumber % configurationsWorkerLimit;
                var createPayload = $$$"""{"key":{{{routingKey}}},"id":"game-{{{gameNumber}}}","token":"secret","command":"CreateItem","args":{"itemId":"ship1","type":"Ship","position":[0,0],"speed":[1,0]}}""";
                AcceptMessage(endpointFactory(routingKey), createPayload);
            }

            var totalMessageCount = ProducerCount * MessagesPerProducer;
            var loadStopwatch = Stopwatch.StartNew();
            await Task.WhenAll(Enumerable.Range(0, ProducerCount)
                .Select(producerIndex => Task.Run(() => ProduceMessages(endpointFactory(producerIndex), producerIndex))));

            var allMessagesProcessed = SpinWait.SpinUntil(
                () => countingDeserializer.ExecutedMoveCount >= totalMessageCount,
                ProcessingCompletionTimeoutMilliseconds);
            loadStopwatch.Stop();
            if (!allMessagesProcessed)
            {
                throw new TimeoutException($"Only {countingDeserializer.ExecutedMoveCount} of {totalMessageCount} moves completed within the timeout.");
            }

            var elapsedTotalSeconds = loadStopwatch.Elapsed.TotalSeconds;
            return new LoadRunResult(totalMessageCount, countingDeserializer.ExecutedMoveCount,
                elapsedTotalSeconds, totalMessageCount / elapsedTotalSeconds,
                workerPool.CollectStatistics().Select(statistics => statistics.GameCount).ToArray());
        }
        finally
        {
            workerPool.StopAll();
        }
    }

    private static void ProduceMessages(Endpoint endpoint, int producerIndex)
    {
        Enumerable
            .Range(0, MessagesPerProducer)
            .ToList()
            .ForEach(sequenceNumber =>
            {
                var requestPayload = BuildRequestPayload(producerIndex, sequenceNumber);
                AcceptMessage(endpoint, requestPayload);
            });
    }

    private static void AcceptMessage(Endpoint endpoint, string requestPayload)
    {
        if (!SpinWait.SpinUntil(() => endpoint.Accept(requestPayload).Accepted, MessageAcceptRetryTimeoutMilliseconds))
        {
            throw new TimeoutException("The endpoint did not accept a benchmark message within the timeout.");
        }
    }

    private static string BuildRequestPayload(int producerIndex, int sequenceNumber)
    {
        var routingKey = producerIndex % 2;
        var gameNumber = sequenceNumber % (GameCount / 2) * 2 + routingKey;

        return string.Concat(
            "{\"key\":", routingKey.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ",\"id\":\"game-", gameNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "\",\"token\":\"secret\",\"command\":\"Move\",\"args\":{\"itemId\":\"ship1\"}}");
    }
}
