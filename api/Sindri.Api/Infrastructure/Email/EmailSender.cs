using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace DevOpsTools.Api.Infrastructure.Email;

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = "SindriLab";
}

public interface IEmailSender
{
    Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default);
}

public sealed class SmtpEmailSender(
    IOptions<SmtpOptions> options,
    ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly SmtpOptions _options = options.Value;

    public async Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Host))
        {
            logger.LogWarning(
                "[Email Console Fallback] Smtp:Host is not configured. Skipping real SMTP send.\nTo: {To}\nSubject: {Subject}\nBody:\n{Body}",
                toEmail,
                subject,
                htmlBody);
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.FromEmail))
        {
            logger.LogWarning(
                "[Email Console Fallback] Smtp:FromEmail is not configured. Skipping real SMTP send.\nTo: {To}\nSubject: {Subject}\nBody:\n{Body}",
                toEmail,
                subject,
                htmlBody);
            return;
        }

        using var message = new MailMessage
        {
            From = new MailAddress(_options.FromEmail, string.IsNullOrWhiteSpace(_options.FromName) ? "SindriLab" : _options.FromName),
            Subject = subject,
            Body = htmlBody,
            IsBodyHtml = true
        };
        message.To.Add(new MailAddress(toEmail));

        using var client = new SmtpClient(_options.Host, _options.Port)
        {
            DeliveryMethod = SmtpDeliveryMethod.Network,
            EnableSsl = _options.UseSsl,
            UseDefaultCredentials = false
        };

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            client.Credentials = new NetworkCredential(_options.Username, _options.Password);
        }

        try
        {
            await client.SendMailAsync(message, ct);
            logger.LogInformation("Email sent to {To} via {Host}:{Port} (Subject: {Subject}).", toEmail, _options.Host, _options.Port, subject);
        }
        catch (SmtpException ex)
        {
            logger.LogError(
                ex,
                "SMTP send failed to {To} via {Host}:{Port}. StatusCode={StatusCode}. Message={Message}",
                toEmail,
                _options.Host,
                _options.Port,
                ex.StatusCode,
                ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Unexpected error sending email to {To} via {Host}:{Port}. Message={Message}",
                toEmail,
                _options.Host,
                _options.Port,
                ex.Message);
            throw;
        }
    }
}
