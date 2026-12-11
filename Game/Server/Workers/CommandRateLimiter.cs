namespace GameServer.Workers;

using GameServer.Messaging;

public sealed class CommandRateLimiter : IGameRateLimiter
{
    private readonly double _bucketCapacity;
    private readonly double _tokensRefilledPerSecond;
    private readonly Dictionary<string, TokenBucketState> _bucketsByGameId = new();
    private readonly object _syncLock = new();

    public CommandRateLimiter(double bucketCapacity, double tokensRefilledPerSecond)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bucketCapacity, 1, nameof(bucketCapacity));
        ArgumentOutOfRangeException.ThrowIfNegative(tokensRefilledPerSecond, nameof(tokensRefilledPerSecond));
        if (!double.IsFinite(bucketCapacity))
        {
            throw new ArgumentOutOfRangeException(nameof(bucketCapacity), "Capacity must be finite.");
        }
        if (!double.IsFinite(tokensRefilledPerSecond))
        {
            throw new ArgumentOutOfRangeException(nameof(tokensRefilledPerSecond), "Refill rate must be finite.");
        }

        _bucketCapacity = bucketCapacity;
        _tokensRefilledPerSecond = tokensRefilledPerSecond;
    }

    public bool TryAdmit(string gameId, DateTimeOffset currentTime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

        lock (_syncLock)
        {
            var currentState = _bucketsByGameId.TryGetValue(gameId, out var stored)
                ? stored
                : new TokenBucketState(_bucketCapacity, currentTime);

            var refillAt = currentTime > currentState.LastRefillAt ? currentTime : currentState.LastRefillAt;
            var elapsedSeconds = (refillAt - currentState.LastRefillAt).TotalSeconds;
            var availableTokens = Math.Min(
                _bucketCapacity,
                currentState.AvailableTokens + elapsedSeconds * _tokensRefilledPerSecond);

            var commandAdmitted = availableTokens >= 1;
            var remainingTokens = availableTokens;
            if (commandAdmitted)
            {
                remainingTokens--;
            }

            _bucketsByGameId[gameId] = new TokenBucketState(remainingTokens, refillAt);

            return commandAdmitted;
        }
    }

    private sealed record TokenBucketState(double AvailableTokens, DateTimeOffset LastRefillAt);
}
