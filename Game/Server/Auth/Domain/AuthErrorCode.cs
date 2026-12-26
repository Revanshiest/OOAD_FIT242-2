namespace GameServer.Auth.Domain;

public readonly record struct AuthErrorCode(string Value)
{
    public static AuthErrorCode InvalidPlayerId => new(nameof(InvalidPlayerId));
    public static AuthErrorCode InvalidEmail => new(nameof(InvalidEmail));
    public static AuthErrorCode InvalidVerificationCode => new(nameof(InvalidVerificationCode));
    public static AuthErrorCode PlayerIdAlreadyExists => new(nameof(PlayerIdAlreadyExists));
    public static AuthErrorCode EmailAlreadyExists => new(nameof(EmailAlreadyExists));
    public static AuthErrorCode AccountNotFound => new(nameof(AccountNotFound));
    public static AuthErrorCode ChallengeNotFound => new(nameof(ChallengeNotFound));
    public static AuthErrorCode ChallengeExpired => new(nameof(ChallengeExpired));
    public static AuthErrorCode ChallengeAlreadyUsed => new(nameof(ChallengeAlreadyUsed));
    public static AuthErrorCode ChallengeAttemptsExhausted => new(nameof(ChallengeAttemptsExhausted));
    public static AuthErrorCode ResendCooldownActive => new(nameof(ResendCooldownActive));
    public static AuthErrorCode DeliveryUnconfirmed => new(nameof(DeliveryUnconfirmed));
    public static AuthErrorCode MailDeliveryFailed => new(nameof(MailDeliveryFailed));
    public static AuthErrorCode MailDeliveryTimedOut => new(nameof(MailDeliveryTimedOut));
    public static AuthErrorCode InvalidSessionToken => new(nameof(InvalidSessionToken));
    public static AuthErrorCode SessionNotFound => new(nameof(SessionNotFound));
    public static AuthErrorCode SessionExpired => new(nameof(SessionExpired));
    public static AuthErrorCode SessionRevoked => new(nameof(SessionRevoked));
    public static AuthErrorCode InvalidPassword => new(nameof(InvalidPassword));
    public static AuthErrorCode InvalidCredentials => new(nameof(InvalidCredentials));
    public static AuthErrorCode ForbiddenItemAccess => new(nameof(ForbiddenItemAccess));

    public override string ToString() => Value;
}
