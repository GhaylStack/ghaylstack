using System.Globalization;
using System.Net;

namespace GhaylStack.Framework.Mailing;

public static class HtmlEmail
{
    public static string Encode(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return WebUtility.HtmlEncode(value);
    }

    /// <summary>Wraps trusted HTML. Encode any externally supplied text before inserting it into the body.</summary>
    public static string Shell(string heading, string innerHtml)
    {
        ArgumentNullException.ThrowIfNull(heading);
        ArgumentNullException.ThrowIfNull(innerHtml);

        var title = Encode(heading);
        return $"""
            <!doctype html>
            <html dir="auto">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>{title}</title>
            </head>
            <body style="margin:0;background-color:#f2f5f7">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#f2f5f7">
                <tr>
                  <td align="center" style="padding:24px 12px">
                    <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="max-width:600px;background-color:#ffffff;border-radius:12px">
                      <tr>
                        <td dir="auto" style="padding:28px;text-align:start;color:#17283b;font-family:system-ui,-apple-system,'Segoe UI',Arial,sans-serif;font-size:16px;line-height:1.6">
                          <h1 dir="auto" style="margin:0 0 20px;font-size:24px;line-height:1.3">{title}</h1>
                          {innerHtml}
                        </td>
                      </tr>
                    </table>
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;
    }

    /// <summary>Renders a link. The caller is responsible for approving the action URL and its destination.</summary>
    public static string LinkAction(string heading, string intro, string actionUrl, string actionLabel)
    {
        ArgumentNullException.ThrowIfNull(heading);
        ArgumentNullException.ThrowIfNull(intro);
        ArgumentNullException.ThrowIfNull(actionUrl);
        ArgumentNullException.ThrowIfNull(actionLabel);

        var instructions = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
            ? "إذا لم يعمل الزر، فانسخ هذا العنوان والصقه في المتصفح."
            : "If the button does not work, copy and paste this address into your browser.";
        var body = $"""
            <p dir="auto" style="margin:0 0 20px">{Encode(intro)}</p>
            <p style="margin:0 0 24px">
              <a href="{Encode(actionUrl)}" dir="auto" style="display:inline-block;background-color:#07564e;color:#ffffff;padding:12px 22px;border-radius:6px;font-weight:600;text-decoration:none">{Encode(actionLabel)}</a>
            </p>
            <p dir="auto" style="margin:0 0 6px;font-size:14px">{instructions}</p>
            <p dir="ltr" style="margin:0;font-size:14px;overflow-wrap:anywhere;word-break:break-all">
              <a href="{Encode(actionUrl)}" style="color:#07564e;text-decoration:underline">{Encode(actionUrl)}</a>
            </p>
            """;
        return Shell(heading, body);
    }

    public static string Notice(string heading, string message)
    {
        ArgumentNullException.ThrowIfNull(heading);
        ArgumentNullException.ThrowIfNull(message);
        return Shell(heading, $"<p dir=\"auto\" style=\"margin:0\">{Encode(message)}</p>");
    }
}
