using MailKit.Security;

namespace GhaylStack.Framework.Mailing;

/// <summary>Configures the sender and the transport used for outgoing mail.</summary>
public sealed class MailOptions
{
    public bool UseSendGrid { get; set; }

    public string? From { get; set; }

    public string? DisplayName { get; set; }

    public SmtpOptions? Smtp { get; set; }

    public SendGridOptions? SendGrid { get; set; }
}

/// <summary>SMTP connection settings with a required STARTTLS upgrade by default.</summary>
public sealed class SmtpOptions
{
    public string? Host { get; set; }

    public int Port { get; set; }

    public string? UserName { get; set; }

    public string? Password { get; set; }

    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.StartTls;
}

/// <summary>Keeps the SendGrid sender details separate from the common mail settings.</summary>
public sealed class SendGridOptions
{
    public string? ApiKey { get; set; }

    public string? From { get; set; }

    public string? DisplayName { get; set; }
}
