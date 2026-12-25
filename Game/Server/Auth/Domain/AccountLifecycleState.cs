namespace GameServer.Auth.Domain;

public enum AccountLifecycleStatus
{
    PendingVerification = 0,
    Active = 1
}

public interface IAccountLifecycleState
{
    AccountLifecycleStatus Status { get; }
    AuthResult<IAccountLifecycleState> Activate();
}

public sealed class PendingVerificationAccountState : IAccountLifecycleState
{
    public AccountLifecycleStatus Status => AccountLifecycleStatus.PendingVerification;

    public AuthResult<IAccountLifecycleState> Activate() =>
        AuthResult<IAccountLifecycleState>.Success(new ActiveAccountState());
}

public sealed class ActiveAccountState : IAccountLifecycleState
{
    public AccountLifecycleStatus Status => AccountLifecycleStatus.Active;

    public AuthResult<IAccountLifecycleState> Activate() =>
        AuthResult<IAccountLifecycleState>.Success(this);
}
