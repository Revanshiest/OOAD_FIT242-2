namespace GameServer.Auth.Domain;

public sealed record AuthResult<TValue>
{
    private readonly TValue? _value;
    private readonly AuthFailure? _failure;

    private AuthResult(bool isSuccess, TValue? value, AuthFailure? failure)
    {
        IsSuccess = isSuccess;
        _value = value;
        _failure = failure;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    public TValue Value =>
        IsSuccess
            ? _value!
            : throw new InvalidOperationException($"AuthResult represents a failure: {_failure?.ErrorCode}.");

    public AuthFailure Failure =>
        !IsSuccess
            ? _failure!
            : throw new InvalidOperationException("AuthResult represents a success and has no failure.");

    public static AuthResult<TValue> Success(TValue value) =>
        new(true, value ?? throw new ArgumentNullException(nameof(value)), null);

    public static AuthResult<TValue> Fail(AuthFailure failure) =>
        new(false, default, failure ?? throw new ArgumentNullException(nameof(failure)));

    public static AuthResult<TValue> Fail(AuthErrorCode errorCode, string message) =>
        Fail(AuthFailure.Create(errorCode, message));

    public AuthResult<TResult> Map<TResult>(Func<TValue, TResult> projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        return IsSuccess
            ? AuthResult<TResult>.Success(projection(_value!))
            : AuthResult<TResult>.Fail(_failure!);
    }

    public AuthResult<TResult> Bind<TResult>(Func<TValue, AuthResult<TResult>> binder)
    {
        ArgumentNullException.ThrowIfNull(binder);
        return IsSuccess ? binder(_value!) : AuthResult<TResult>.Fail(_failure!);
    }

    public Task<AuthResult<TResult>> BindAsync<TResult>(Func<TValue, Task<AuthResult<TResult>>> binder)
    {
        ArgumentNullException.ThrowIfNull(binder);
        return IsSuccess ? binder(_value!) : Task.FromResult(AuthResult<TResult>.Fail(_failure!));
    }

    public TResult Match<TResult>(Func<TValue, TResult> whenSuccess, Func<AuthFailure, TResult> whenFailure)
    {
        ArgumentNullException.ThrowIfNull(whenSuccess);
        ArgumentNullException.ThrowIfNull(whenFailure);
        return IsSuccess ? whenSuccess(_value!) : whenFailure(_failure!);
    }
}
