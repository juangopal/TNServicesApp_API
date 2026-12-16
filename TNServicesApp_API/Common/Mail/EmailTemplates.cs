using System.Net;

namespace TNServicesApp_API.Common.Mail;

/// <summary>
/// Central e-mail templates. Every dynamic value is HTML-encoded.
/// Rule: never put passwords, tokens or sensitive records in an e-mail.
/// [16-12-2026] Mail apps ignore style sheets and block pictures, so: tables, inline styles, no images, no links.
/// </summary>
public static class EmailTemplates
{
    public static EmailMessage AccountCreated(string toEmail, string name) => new(
        toEmail, name,
        "Your TN Services account is ready",
        Layout("Welcome", "An account has been created for you.",
            $"<p>Hello {Encode(name)},</p><p>An account has been created for you on TN Services. " +
            "Your administrator will share how to sign in.</p>" +
            "<p>If you did not expect this e-mail, please contact your administrator.</p>"),
        $"Hello {name},\n\nAn account has been created for you on TN Services. Your administrator will share how to sign in.",
        "account_created");

    /// <summary>[16-12-2026] Sent after every successful sign-in: when, on which device, from which IP address.</summary>
    public static EmailMessage NewSignInAlert(string toEmail, string name, DateTime atUtc, string device, string? ip)
    {
        var when = TimeZoneInfo.ConvertTimeFromUtc(atUtc, Ist).ToString("dd-MM-yyyy, hh:mm tt", System.Globalization.CultureInfo.InvariantCulture) + " IST";
        ip ??= "Unknown";

        return new EmailMessage(
            toEmail, name,
            "New sign-in to your TN Services account",
            Layout("New sign-in", $"{when}, {device}",
                $"""
                <p style="margin:0 0 16px">Hello {Encode(name)},</p>
                <p style="margin:0 0 20px">Your account was just signed in. If you were signed in anywhere else, that session has ended.</p>
                <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f6f7fb;border-radius:10px">
                {Row("Time", when)}{Row("Device", device)}{Row("IP address", ip)}
                </table>
                <p style="margin:20px 0 0"><strong>Was this you?</strong> Then there is nothing to do.</p>
                <p style="margin:8px 0 0"><strong style="color:#b93a2c">Not you?</strong> Contact your administrator straight away, or reply to this message.</p>
                """),
            $"""
            Hello {name},

            Your account was just signed in. If you were signed in anywhere else, that session has ended.

            Time: {when}
            Device: {device}
            IP address: {ip}

            Was this you? Then there is nothing to do.
            Not you? Contact your administrator straight away, or reply to this message.

            We never ask for your password by e-mail.
            """,
            "sign_in_alert");
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);

    private static string Row(string label, string value) =>
        $"""<tr><td style="padding:10px 8px 10px 16px;font-size:13px;color:#5f6a7c;width:70px;white-space:nowrap">{label}</td><td style="padding:10px 12px 10px 0;font-size:14px;font-weight:600">{Encode(value)}</td></tr>""";

    private static readonly TimeZoneInfo Ist = FindIst();

    private static TimeZoneInfo FindIst()
    {
        foreach (var id in new[] { "India Standard Time", "Asia/Kolkata" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
    }

    /// <param name="preview">The grey line an inbox shows next to the subject.</param>
    private static string Layout(string title, string preview, string bodyHtml) =>
        $"""
        <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>{Encode(title)}</title></head>
        <body style="margin:0;background:#eef1f5;font-family:'Segoe UI',Arial,sans-serif;color:#1b2430">
        <div style="display:none;max-height:0;overflow:hidden">{Encode(preview)}</div>
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td align="center" style="padding:32px 12px">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:520px;background:#ffffff;border-radius:16px;border:1px solid #dce1e8;overflow:hidden">
        <tr><td align="center" style="padding:28px 24px 22px;background-color:#eceeff;background-image:linear-gradient(112deg,#dfe3ff,#f7f8ff 55%,#fbe7e7)">
        <div style="font-size:13px;font-weight:600;letter-spacing:.08em;color:#4451c0">TN SERVICES</div>
        <div style="padding-top:6px;font-size:22px;font-weight:700">{Encode(title)}</div></td></tr>
        <tr><td style="padding:24px 28px 28px;font-size:15px;line-height:1.6">{bodyHtml}</td></tr>
        <tr><td align="center" style="padding:16px 24px;font-size:12px;line-height:1.5;color:#5f6a7c;border-top:1px solid #e7eaf0">Automated message. We never ask for your password by e-mail.</td></tr>
        </table></td></tr></table></body></html>
        """;
}
