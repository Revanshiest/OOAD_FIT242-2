using System.Collections.Frozen;
using GameServer.Auth.Domain;

namespace GameServer.Auth.Infrastructure.Sqlite;

internal static class SqliteLifecycleStateMapper
{
    private static readonly FrozenDictionary<AccountLifecycleStatus, Func<IAccountLifecycleState>> AccountStateFactories =
        new Dictionary<AccountLifecycleStatus, Func<IAccountLifecycleState>>
        {
            [AccountLifecycleStatus.PendingVerification] = () => new PendingVerificationAccountState(),
            [AccountLifecycleStatus.Active] = () => new ActiveAccountState()
        }.ToFrozenDictionary();

    private static readonly FrozenDictionary<ChallengeLifecycleStatus, Func<IChallengeLifecycleState>> ChallengeStateFactories =
        new Dictionary<ChallengeLifecycleStatus, Func<IChallengeLifecycleState>>
        {
            [ChallengeLifecycleStatus.Delivering] = () => new DeliveringChallengeState(),
            [ChallengeLifecycleStatus.Pending] = () => new PendingChallengeState(),
            [ChallengeLifecycleStatus.Verified] = () => new VerifiedChallengeState(),
            [ChallengeLifecycleStatus.Exhausted] = () => new ExhaustedChallengeState(),
            [ChallengeLifecycleStatus.Expired] = () => new ExpiredChallengeState()
        }.ToFrozenDictionary();

    private static readonly FrozenDictionary<SessionLifecycleStatus, Func<ISessionLifecycleState>> SessionStateFactories =
        new Dictionary<SessionLifecycleStatus, Func<ISessionLifecycleState>>
        {
            [SessionLifecycleStatus.Active] = () => new ActiveSessionState(),
            [SessionLifecycleStatus.Revoked] = () => new RevokedSessionState(),
            [SessionLifecycleStatus.Expired] = () => new ExpiredSessionState()
        }.ToFrozenDictionary();

    public static IAccountLifecycleState ToAccountState(int rawStatus) =>
        ResolveFactory(AccountStateFactories, (AccountLifecycleStatus)rawStatus)();

    public static IChallengeLifecycleState ToChallengeState(int rawStatus) =>
        ResolveFactory(ChallengeStateFactories, (ChallengeLifecycleStatus)rawStatus)();

    public static ISessionLifecycleState ToSessionState(int rawStatus) =>
        ResolveFactory(SessionStateFactories, (SessionLifecycleStatus)rawStatus)();

    private static Func<TState> ResolveFactory<TStatus, TState>(
        FrozenDictionary<TStatus, Func<TState>> factories,
        TStatus status)
        where TStatus : notnull =>
        factories.GetValueOrDefault(status)
        ?? throw new InvalidDataException($"Unsupported persisted lifecycle status: {status}.");
}
