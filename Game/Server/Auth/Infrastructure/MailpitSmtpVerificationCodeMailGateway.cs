using System.Net.Mail;
using System.Net.Sockets;
using System.Text;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class MailpitSmtpVerificationCodeMailGateway(AuthConfiguration configuration) : IVerificationCodeMailGateway
{
    private const string FailureOperationName = "auth.mail.send";

    private readonly AuthConfiguration _configuration =
        (configuration ?? throw new ArgumentNullException(nameof(configuration))).Validate();

    public async Task<AuthResult<AuthUnit>> SendVerificationCodeAsync(
        VerificationCodeEmailMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        FormattedVerificationEmail formattedEmail = VerificationEmailFormatter.Format(message);
        using CancellationTokenSource timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(_configuration.SmtpTimeout);

        try
        {
            using SmtpClient smtpClient = CreateSmtpClient();
            using MailMessage mailMessage = CreateMailMessage(message.RecipientEmail, formattedEmail);
            await smtpClient.SendMailAsync(mailMessage, timeoutSource.Token).ConfigureAwait(false);
            return AuthResult<AuthUnit>.Success(new AuthUnit());
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            global::Game.OperationFailures.Record(FailureOperationName, exception, message.PlayerId.Value);
            return AuthResult<AuthUnit>.Fail(
                AuthErrorCode.MailDeliveryTimedOut,
                "Verification email delivery timed out.");
        }
        catch (Exception exception) when (exception is SmtpException or IOException or SocketException)
        {
            global::Game.OperationFailures.Record(FailureOperationName, exception, message.PlayerId.Value);
            return AuthResult<AuthUnit>.Fail(
                AuthErrorCode.MailDeliveryFailed,
                "Verification email delivery failed.");
        }
    }

    private SmtpClient CreateSmtpClient() =>
        new(_configuration.SmtpHost, _configuration.SmtpPort)
        {
            DeliveryMethod = SmtpDeliveryMethod.Network,
            EnableSsl = false,
            UseDefaultCredentials = false,
            Timeout = (int)Math.Ceiling(_configuration.SmtpTimeout.TotalMilliseconds)
        };

    private MailMessage CreateMailMessage(EmailAddress recipientEmail, FormattedVerificationEmail formattedEmail) =>
        new(
            _configuration.SenderAddress.Value,
            recipientEmail.Value,
            formattedEmail.Subject,
            formattedEmail.PlainTextBody)
        {
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8,
            IsBodyHtml = false
        };
}
