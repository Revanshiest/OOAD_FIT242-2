namespace GameServer.Auth.Domain;

public readonly record struct Option<TValue>
{
    private readonly TValue? _value;
    private readonly bool _hasValue;

    private Option(TValue value)
    {
        _value = value;
        _hasValue = true;
    }

    public static Option<TValue> None => default;

    public bool IsSome => _hasValue;

    public bool IsNone => !_hasValue;

    public static Option<TValue> Some(TValue value) =>
        new(value ?? throw new ArgumentNullException(nameof(value)));

    public Option<TResult> Map<TResult>(Func<TValue, TResult> projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        return _hasValue
            ? Option<TResult>.Some(projection(_value!))
            : Option<TResult>.None;
    }

    public Option<TResult> Bind<TResult>(Func<TValue, Option<TResult>> binder)
    {
        ArgumentNullException.ThrowIfNull(binder);
        return _hasValue ? binder(_value!) : Option<TResult>.None;
    }

    public TResult Match<TResult>(Func<TValue, TResult> whenSome, Func<TResult> whenNone)
    {
        ArgumentNullException.ThrowIfNull(whenSome);
        ArgumentNullException.ThrowIfNull(whenNone);
        return _hasValue ? whenSome(_value!) : whenNone();
    }

    public TValue GetValueOrDefault(TValue fallbackValue) =>
        _hasValue ? _value! : fallbackValue;
}
