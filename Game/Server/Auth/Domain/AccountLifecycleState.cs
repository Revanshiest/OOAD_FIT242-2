namespace GameServer.Auth.Domain;

public readonly record struct AccountLifecycleStatus(string Value)
{
    public static AccountLifecycleStatus PendingVerification => new(nameof(PendingVerification));
    public static AccountLifecycleStatus Active => new(nameof(Active));

    public override string ToString() => Value;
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
