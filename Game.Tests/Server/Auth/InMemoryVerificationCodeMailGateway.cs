using System.Collections.Concurrent;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace Game.Tests.Server.Auth;

public sealed class InMemoryVerificationCodeMailGateway : IVerificationCodeMailGateway
{
    private readonly ConcurrentQueue<VerificationCodeEmailMessage> _sentMessages = new();
    private AuthResult<AuthUnit> _nextResult = AuthResult<AuthUnit>.Success(new AuthUnit());

    public IReadOnlyList<VerificationCodeEmailMessage> SentMessages => _sentMessages.ToArray();

    public void ConfigureNextResult(AuthResult<AuthUnit> nextResult)
    {
        ArgumentNullException.ThrowIfNull(nextResult);
        _nextResult = nextResult;
    }

    public Task<AuthResult<AuthUnit>> SendVerificationCodeAsync(
        VerificationCodeEmailMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        return _nextResult.IsSuccess
            ? RecordAndSucceed(message)
            : Task.FromResult(_nextResult);
    }

    public VerificationCodeEmailMessage GetLastMessageFor(PlayerId playerId) =>
        _sentMessages
            .Reverse()
            .First(message => message.PlayerId == playerId);

    private Task<AuthResult<AuthUnit>> RecordAndSucceed(VerificationCodeEmailMessage message)
    {
        _sentMessages.Enqueue(message);
        return Task.FromResult(AuthResult<AuthUnit>.Success(new AuthUnit()));
    }
}
