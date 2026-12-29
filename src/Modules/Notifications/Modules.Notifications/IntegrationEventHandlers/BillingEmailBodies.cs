using System.Globalization;
using System.Text;
using GhaylStack.Framework.Mailing;

namespace GhaylStack.Modules.Notifications.IntegrationEventHandlers;

internal static class BillingEmailBodies
{
    public static (string Subject, string Body, string TextBody) NearingExpiry(
        string tenantName, string? planKey, DateTime validUpto, int daysRemaining)
    {
        var days = daysRemaining.ToString(CultureInfo.InvariantCulture);
        var subject = daysRemaining <= 1
            ? "Your subscription expires tomorrow"
            : $"Your subscription expires in {days} days";
        var message = Greet(subject, tenantName);
        message.Paragraph(
            Text("Your "), Plan(planKey), Text(" plan is valid through "), Date(validUpto),
            Text($". You have {days} {(daysRemaining == 1 ? "day" : "days")} remaining."));
        message.Paragraph(Text("Contact your account operator to renew before service is interrupted."));
        return message.Render();
    }

    public static (string Subject, string Body, string TextBody) EnteredGrace(
        string tenantName, string? planKey, DateTime validUpto, DateTime graceEnds)
    {
        var message = Greet("Your subscription has lapsed — grace period active", tenantName);
        message.Paragraph(
            Text("Your "), Plan(planKey), Text(" plan expired on "), Date(validUpto),
            Text(". Your service continues through "), Date(graceEnds), Text(" during the grace period."));
        message.Paragraph(Text("Contact your account operator to renew before the grace period ends."));
        return message.Render();
    }

    public static (string Subject, string Body, string TextBody) Expired(
        string tenantName, string? planKey, DateTime validUpto)
    {
        var message = Greet("Your subscription has expired", tenantName);
        message.Paragraph(
            Text("Your "), Plan(planKey), Text(" plan expired on "), Date(validUpto),
            Text(". The grace period is over and your access is suspended."));
        message.Paragraph(Text("Contact your account operator to renew your subscription and restore access."));
        return message.Render();
    }

    public static (string Subject, string Body, string TextBody) InvoiceIssued(
        string invoiceNumber, decimal amount, string currency, DateTime? dueAtUtc)
    {
        var message = new Message($"Invoice {invoiceNumber} issued");
        var total = amount.ToString("F2", CultureInfo.InvariantCulture) + " " + currency;
        message.Paragraph(
            Text("Invoice "), Strong(invoiceNumber), Text(" is ready. The amount due is "), Strong(total), Text("."));
        if (dueAtUtc.HasValue)
        {
            message.Paragraph(Text("Due by "), Date(dueAtUtc.Value), Text("."));
        }

        message.Paragraph(Text("Open your dashboard to view and download the invoice."));
        return message.Render();
    }

    private static Message Greet(string subject, string tenantName)
    {
        var message = new Message(subject);
        message.Paragraph(Text("Hello "), Text(tenantName), Text(","));
        return message;
    }

    private static Part Plan(string? key) => Strong(key ?? "current");

    private static Part Date(DateTime value) =>
        Strong(value.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture));

    private static Part Text(string value) => new(value, false);

    private static Part Strong(string value) => new(value, true);

    private readonly record struct Part(string Value, bool Emphasize);

    // Both alternatives consume the same paragraph sequence. Only the renderer introduces markup.
    private sealed class Message(string subject)
    {
        private const string Footer = "This is an automated message.";
        private readonly StringBuilder _plain = new(subject);
        private readonly StringBuilder _html = new();

        internal void Paragraph(params ReadOnlySpan<Part> parts)
        {
            _plain.AppendLine().AppendLine();
            _html.Append("<p style=\"font-size:15px;line-height:1.6;color:#334155;\">");
            foreach (var part in parts)
            {
                _plain.Append(part.Value);
                var content = HtmlEmail.Encode(part.Value);
                if (part.Emphasize)
                {
                    _html.Append("<strong>").Append(content).Append("</strong>");
                }
                else
                {
                    _html.Append(content);
                }
            }

            _html.Append("</p>");
        }

        internal (string Subject, string Body, string TextBody) Render()
        {
            var html = $"{_html}<p style=\"margin-top:24px;font-size:12px;color:#6b7280;\">{Footer}</p>";
            var text = $"{_plain}{Environment.NewLine}{Environment.NewLine}{Footer}";
            return (subject, HtmlEmail.Shell(subject, html), text);
        }
    }
}
