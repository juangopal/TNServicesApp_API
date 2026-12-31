using TNServicesApp_API.Common.Data;

namespace TNServicesApp_API.Common.Mail;

/// <summary>
/// [27-12-2026] New (owner: "Government of Tamil Nadu must be included and the ceremony name must be mentioned on the top as a main
/// heading ... Government of Tamil Nadu / Education Services / Ceremony headings(as main title) ... based on the services(domain)
/// will have to update the UI headings"): the three lines on top of every mail. Service: the domain the mail belongs to
/// ("Education Services", from Domains in appsettings). Title: that domain's own main title (Education: the ceremony); none: the
/// service line is the main title.
/// </summary>
public sealed record MailHeading(string Service, string? Title)
{
    public const string Government = "Government of Tamil Nadu";
}

/// <summary>[27-12-2026] A domain's main title for its mails (Education: the current ceremony). Registered per domain code (keyed
/// service); a domain without one gets mails headed by its service name.</summary>
public interface IMailTitleSource
{
    Task<string?> MailTitleAsync(CancellationToken ct);
}

/// <summary>[27-12-2026] The heading of a domain's mails, in one place for every mail (sign-in codes, people, ceremonies).</summary>
public sealed class MailHeadings(IDomainRegistry domains, IServiceProvider services)
{
    /// <summary>The heading with a known title (a ceremony's own mails name that ceremony, which may not be the current one).</summary>
    public MailHeading For(string domain, string? title) =>
        new($"{domains.Public.FirstOrDefault(d => d.Code == domain)?.Name ?? "TN"} Services", title);

    /// <summary>The heading with the domain's current title (Education: the kept lists' current ceremony, no extra database read).</summary>
    public async Task<MailHeading> ForAsync(string domain, CancellationToken ct) =>
        For(domain, services.GetKeyedService<IMailTitleSource>(domain) is { } source ? await source.MailTitleAsync(ct) : null);
}
