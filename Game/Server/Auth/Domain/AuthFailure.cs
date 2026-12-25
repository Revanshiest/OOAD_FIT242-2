namespace GameServer.Auth.Domain;

public sealed record AuthFailure(AuthErrorCode ErrorCode, string Message)
{
    public static AuthFailure Create(AuthErrorCode errorCode, string message) =>
        new(
            errorCode,
            string.IsNullOrWhiteSpace(message)
                ? throw new ArgumentException("Failure message must not be empty.", nameof(message))
                : message);
}
