namespace GameServer.Auth.Domain;

public enum AuthErrorCode
{
    InvalidPlayerId = 0,
    InvalidEmail = 1,
    InvalidVerificationCode = 2,
    PlayerIdAlreadyExists = 3,
    EmailAlreadyExists = 4,
    AccountNotFound = 5,
    ChallengeNotFound = 6,
    ChallengeExpired = 7,
    ChallengeAlreadyUsed = 8,
    ChallengeAttemptsExhausted = 9,
    ResendCooldownActive = 10,
    MailDeliveryFailed = 11,
    MailDeliveryTimedOut = 12,
    InvalidSessionToken = 13,
    SessionNotFound = 14,
    SessionExpired = 15,
    SessionRevoked = 16,
    InvalidPassword = 17,
    InvalidCredentials = 18,
    ForbiddenItemAccess = 19
}
