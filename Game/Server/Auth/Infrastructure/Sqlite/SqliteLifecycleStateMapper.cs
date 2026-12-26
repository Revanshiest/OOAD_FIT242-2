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

    private static readonly FrozenDictionary<AccountLifecycleStatus, int> AccountValues =
        new Dictionary<AccountLifecycleStatus, int>
        {
            [AccountLifecycleStatus.PendingVerification] = 0,
            [AccountLifecycleStatus.Active] = 1
        }.ToFrozenDictionary();

    public static int Encode(AccountLifecycleStatus value) => AccountValues[value];

    public static IAccountLifecycleState ToAccountState(int code) =>
        AccountStateFactories[Decode(AccountValues, code)]();

    private static readonly FrozenDictionary<SessionLifecycleStatus, int> SessionValues =
        new Dictionary<SessionLifecycleStatus, int>
        {
            [SessionLifecycleStatus.Active] = 0,
            [SessionLifecycleStatus.Revoked] = 1,
            [SessionLifecycleStatus.Expired] = 2
        }.ToFrozenDictionary();

    public static int Encode(SessionLifecycleStatus value) => SessionValues[value];

    public static ISessionLifecycleState ToSessionState(int code) =>
        SessionStateFactories[Decode(SessionValues, code)]();

    private static readonly FrozenDictionary<ChallengeLifecycleStatus, int> ChallengeValues =
        new Dictionary<ChallengeLifecycleStatus, int>
        {
            [ChallengeLifecycleStatus.Pending] = 0,
            [ChallengeLifecycleStatus.Verified] = 1,
            [ChallengeLifecycleStatus.Exhausted] = 2,
            [ChallengeLifecycleStatus.Expired] = 3,
            [ChallengeLifecycleStatus.Delivering] = 4
        }.ToFrozenDictionary();

    public static int Encode(ChallengeLifecycleStatus value) => ChallengeValues[value];

    public static IChallengeLifecycleState ToChallengeState(int code) =>
        ChallengeStateFactories[Decode(ChallengeValues, code)]();

    private static readonly FrozenDictionary<AuthFlowType, int> PurposeValues =
        new Dictionary<AuthFlowType, int>
        {
            [AuthFlowType.Registration] = 0,
            [AuthFlowType.Login] = 1
        }.ToFrozenDictionary();

    public static int Encode(AuthFlowType value) => PurposeValues[value];

    public static AuthFlowType ToPurpose(int code) =>
        Decode(PurposeValues, code);

    private static T Decode<T>(FrozenDictionary<T, int> values, int code) where T : struct =>
        values.Where(pair => pair.Value == code).Select(pair => (T?)pair.Key).SingleOrDefault()
            ?? throw new InvalidDataException($"Unsupported persisted status: {code}.");
}
