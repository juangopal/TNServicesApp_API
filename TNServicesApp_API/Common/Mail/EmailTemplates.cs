using System.Net;

namespace TNServicesApp_API.Common.Mail;

/// <summary>
/// Central e-mail templates. Every dynamic value is HTML-encoded.
/// Rule: never put passwords, tokens or sensitive records in an e-mail.
/// </summary>
public static class EmailTemplates
{
    public static EmailMessage AccountCreated(string toEmail, string name)
    {
        var n = WebUtility.HtmlEncode(name);
        return new EmailMessage(
            toEmail, name,
            "Your TN Services account is ready",
            Layout("Welcome", $"<p>Hello {n},</p><p>An account has been created for you on TN Services. " +
                              "Your administrator will share how to sign in.</p>" +
                              "<p>If you did not expect this e-mail, please contact your administrator.</p>"),
            $"Hello {name},\n\nAn account has been created for you on TN Services. Your administrator will share how to sign in.",
            "account_created");
    }

    public static EmailMessage NewSignInAlert(string toEmail, string name, DateTime atUtc)
    {
        var n = WebUtility.HtmlEncode(name);
        var when = TimeZoneInfo.ConvertTimeFromUtc(atUtc, Ist).ToString("dd-MM-yyyy hh:mm tt") + " IST";
        return new EmailMessage(
            toEmail, name,
            "New sign-in to your TN Services account",
            Layout("New sign-in", $"<p>Hello {n},</p><p>Your account was signed in on {when}. " +
                                  "Any other open session was signed out.</p>" +
                                  "<p>If this wasn't you, contact your administrator immediately.</p>"),
            $"Hello {name},\n\nYour account was signed in on {when}. If this wasn't you, contact your administrator.",
            "sign_in_alert");
    }

    private static readonly TimeZoneInfo Ist = FindIst();

    private static TimeZoneInfo FindIst()
    {
        foreach (var id in new[] { "India Standard Time", "Asia/Kolkata" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
    }

    private static string Layout(string title, string bodyHtml) =>
        $"""
        <!doctype html><html><body style="margin:0;background:#eef1f5;font-family:Segoe UI,Arial,sans-serif;color:#1b2430">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td align="center" style="padding:24px">
        <table role="presentation" width="560" cellpadding="0" cellspacing="0" style="max-width:560px;background:#ffffff;border-radius:12px;border:1px solid #dce1e8">
        <tr><td style="padding:20px 24px;border-bottom:1px solid #dce1e8;font-size:18px;font-weight:700">{WebUtility.HtmlEncode(title)}</td></tr>
        <tr><td style="padding:20px 24px;font-size:14px;line-height:1.6">{bodyHtml}</td></tr>
        <tr><td style="padding:16px 24px;font-size:12px;color:#8a94a6;border-top:1px solid #dce1e8">This is an automated message. Please do not reply.</td></tr>
        </table></td></tr></table></body></html>
        """;
}
