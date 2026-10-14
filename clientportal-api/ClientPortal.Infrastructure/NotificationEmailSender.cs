using System.Net.Mail;
using ClientPortal.Core.Abstractions;
using MassTransit;
using Microsoft.Extensions.Options;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Infrastructure;

public sealed class RabbitMqSettings
{
    public const string Section = "RabbitMqSettings";

    /// <summary>The broker Notification Service listens on (the same one the other services publish to). Empty means no broker.</summary>
    public string Uri { get; set; } = string.Empty;
}

public sealed class EmailSettings
{
    public const string Section = "Email";

    /// <summary>The sender name shown on every message (the address is Notification Service's).</summary>
    public string FromName { get; set; } = "Client Portal";

    /// <summary>Where clients' replies go: the agency's billing mailbox. Empty means replies go to the sender address.</summary>
    public string ReplyTo { get; set; } = string.Empty;

    /// <summary>Only write messages to the log. For development; production refuses to start without a broker unless this is set.</summary>
    public bool LogOnly { get; set; }
}

/// <summary>
/// Hands every email to Notification Service over the message bus; that service delivers it. Publishing is asynchronous, so a successful
/// call means the message was handed over, not that it was delivered: a bounce is not reported back. A broker that cannot be reached is
/// thrown to the caller, which records it (an invoice delivery, a reminder run).
/// </summary>
public sealed class NotificationEmailSender(IPublishEndpoint bus, IOptions<EmailSettings> options) : IEmailSender
{
    public const int MaxBodyLength = 200_000;
    private readonly EmailSettings _s = options.Value;

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default) =>
        await bus.Publish(Prepare(_s, to, subject, htmlBody), ct);

    /// <summary>
    /// Builds the message. The recipient must be a single valid address and the subject loses any line breaks, so neither a bad address nor
    /// text copied from client data can add headers or extra recipients. Notification Service checks again; failing here lets the caller
    /// see the problem instead of the message disappearing on the other side.
    /// </summary>
    public static SendEmailRequested Prepare(EmailSettings settings, string to, string subject, string htmlBody)
    {
        var recipient = (to ?? string.Empty).Trim();
        if (recipient.Length == 0 || recipient.IndexOfAny([',', ';', '\r', '\n', '<', '>']) >= 0
            || !MailAddress.TryCreate(recipient, out var parsed) || parsed.Address != recipient)
            throw new ArgumentException("The recipient is not a single valid email address.", nameof(to));

        var cleanSubject = new string((subject ?? string.Empty).Where(c => c != '\r' && c != '\n').ToArray()).Trim();
        if (cleanSubject.Length == 0)
            throw new ArgumentException("The subject is empty.", nameof(subject));
        if (string.IsNullOrWhiteSpace(htmlBody) || htmlBody.Length > MaxBodyLength)
            throw new ArgumentException("The message is empty or too large.", nameof(htmlBody));

        return new SendEmailRequested
        {
            To = recipient,
            Subject = cleanSubject,
            HtmlBody = htmlBody,
            FromName = string.IsNullOrWhiteSpace(settings.FromName) ? null : settings.FromName,
            ReplyTo = string.IsNullOrWhiteSpace(settings.ReplyTo) ? null : settings.ReplyTo.Trim(),
            Source = "client-portal",
        };
    }
}
