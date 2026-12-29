using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common.Interfaces;

namespace Renaissance.Infrastructure.Services;

/// <summary>
/// The mailbox MedReach sends from. The user name and password belong in appsettings.{Environment}.Local.json or in
/// environment variables (Email__Password), never in a file that goes to GitHub.
/// </summary>
public class EmailOptions
{
    public const string SectionName = "Email";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public string FromName { get; set; } = "MedReach";
    public string SignInUrl { get; set; } = string.Empty;
}

public class SmtpEmailSender(IOptionsMonitor<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private EmailOptions Options => options.CurrentValue;

    public bool IsSetUp => Options.Host.Length > 0 && Options.From.Length > 0;

    public string SignInUrl => Options.SignInUrl.TrimEnd('/');

    public async Task<string?> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var settings = Options;
        if (!IsSetUp)
        {
            return "This server has no email account to send from yet.";
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);
        try
        {
            using var mail = new MailMessage(new MailAddress(settings.From, settings.FromName, Encoding.UTF8), new MailAddress(message.To, message.ToName, Encoding.UTF8))
            {
                Subject = message.Subject.ReplaceLineEndings(" "),
                SubjectEncoding = Encoding.UTF8,
                Body = message.Text,
                BodyEncoding = Encoding.UTF8
            };
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.Html, Encoding.UTF8, MediaTypeNames.Text.Html));

            using var client = new SmtpClient(settings.Host, settings.Port) { EnableSsl = settings.EnableSsl, UseDefaultCredentials = false };
            if (settings.UserName.Length > 0)
            {
                client.Credentials = new NetworkCredential(settings.UserName, settings.Password);
            }

            await client.SendMailAsync(mail, limit.Token);
            return null;
        }
        catch (Exception ex) when (ex is SmtpException or FormatException or InvalidOperationException or IOException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The message itself holds a password, so only the reason is written down.
            logger.LogWarning("An email could not be sent: {Reason}", ex.InnerException?.Message ?? ex.Message);
            return ex switch
            {
                FormatException => "That is not a valid email address.",
                SmtpFailedRecipientException => "The email address was refused. Check that it is typed correctly.",
                SmtpException { StatusCode: SmtpStatusCode.MustIssueStartTlsFirst or SmtpStatusCode.ClientNotPermitted }
                    => "The email account refused the user name or password in this server's settings.",
                _ => "The email service could not be reached. Check the internet connection and try again."
            };
        }
    }
}
