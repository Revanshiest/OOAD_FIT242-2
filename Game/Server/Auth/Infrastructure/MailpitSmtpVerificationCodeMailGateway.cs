using System.Net.Mail;
using System.Net.Sockets;
using System.Text;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class MailpitSmtpVerificationCodeMailGateway(SmtpSettings configuration) : IVerificationCodeMailGateway
{
    private const string FailureOperationName = "auth.mail.send";

    public MailpitSmtpVerificationCodeMailGateway(AuthConfiguration settings) : this(settings.Smtp)
    {
    }

    private readonly SmtpSettings _configuration =
        (configuration ?? throw new ArgumentNullException(nameof(configuration))).Validate();

    public async Task<AuthResult<AuthUnit>> SendVerificationCodeAsync(
        VerificationCodeEmailMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        FormattedVerificationEmail formattedEmail = VerificationEmailFormatter.Format(message);
        using CancellationTokenSource timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(_configuration.Timeout);

        try
        {
            using SmtpClient smtpClient = CreateSmtpClient();
            using MailMessage mailMessage = CreateMailMessage(message.RecipientEmail, formattedEmail);
            await smtpClient.SendMailAsync(mailMessage, timeoutSource.Token).ConfigureAwait(false);
            return AuthResult<AuthUnit>.Success(new AuthUnit());
        }
        catch (OperationCanceledException exception) when (timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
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
        new(_configuration.Host, _configuration.Port)
        {
            DeliveryMethod = SmtpDeliveryMethod.Network,
            EnableSsl = false,
            UseDefaultCredentials = false,
            Timeout = (int)Math.Ceiling(_configuration.Timeout.TotalMilliseconds)
        };

    private MailMessage CreateMailMessage(EmailAddress recipientEmail, FormattedVerificationEmail formattedEmail) =>
        new(
            _configuration.Sender.Value,
            recipientEmail.Value,
            formattedEmail.Subject,
            formattedEmail.PlainTextBody)
        {
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8,
            IsBodyHtml = false
        };
}
