using GameServer.Auth.Domain;

namespace GameServer.Auth.Application;

public sealed class AuthApplicationService(
    CreateAccountCommandHandler createAccountHandler,
    LoginAccountCommandHandler loginAccountHandler,
    ConfirmVerificationCodeCommandHandler confirmCodeHandler,
    SessionManagementService sessionManagementService)
{
    private readonly CreateAccountCommandHandler _createAccountHandler =
        createAccountHandler ?? throw new ArgumentNullException(nameof(createAccountHandler));
    private readonly LoginAccountCommandHandler _loginAccountHandler =
        loginAccountHandler ?? throw new ArgumentNullException(nameof(loginAccountHandler));
    private readonly ConfirmVerificationCodeCommandHandler _confirmCodeHandler =
        confirmCodeHandler ?? throw new ArgumentNullException(nameof(confirmCodeHandler));
    private readonly SessionManagementService _sessionManagementService =
        sessionManagementService ?? throw new ArgumentNullException(nameof(sessionManagementService));

    public Task<AuthResult<VerificationChallengeIssuedResult>> CreateAccountAsync(
        CreateAccountCommand command,
        CancellationToken cancellationToken) =>
        _createAccountHandler.HandleAsync(command, cancellationToken);

    public AuthResult<AuthenticationCompletedResult> LoginAccount(LoginAccountCommand command) =>
        _loginAccountHandler.Handle(command);

    public AuthResult<AuthenticationCompletedResult> ConfirmVerificationCode(
        ConfirmVerificationCodeCommand command) =>
        _confirmCodeHandler.Handle(command);

    public AuthResult<PlayerSession> ValidateSession(ValidateSessionCommand command) =>
        _sessionManagementService.ValidateSession(command);

    public AuthResult<AuthUnit> RevokeSession(RevokeSessionCommand command) =>
        _sessionManagementService.RevokeSession(command);

    public AuthResult<LobbyStatusResult> GetLobbyStatus(string rawAccessToken) =>
        _sessionManagementService.GetLobbyStatus(rawAccessToken);
}
