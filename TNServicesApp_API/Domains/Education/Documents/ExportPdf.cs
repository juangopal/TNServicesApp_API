using System.Globalization;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Models;

namespace TNServicesApp_API.Domains.Education.Documents;

/// <summary>
/// [02-01-2027] New (the Download feature; owner: "Download format must be PDF so make sure no cut off the data in between the pages
/// ... impress with the best output result"). Any page's download as one PDF (QuestPDF, the invitation's fonts and app header):
///   - page 1: the app header, a title band (title, what it shows, how many rows), the filters in use as chips, a few figures;
///   - the table: its column header repeats at the top of every page; a row NEVER splits across pages (it moves to the next page
///     whole); long text wraps inside its cell, nothing is cut; zebra rows; wide tables (more than 6 columns) on landscape pages;
///   - a grouped table (a constituency and its students): the group's bar always stays with its first row;
///   - details (the Profile): cards of label / value pairs, each kept whole;
///   - later pages: a slim header (the title); every page: who downloaded it and when (from the sign-in), page x of y.
/// </summary>
public static class ExportPdf
{
    // the invitation's palette (the app's design reference: docs/EDUCATION_WORKING_FLOW.txt 21.7)
    private const string Ink = "#1b2430", Muted = "#5f6a7c", Brand = "#3c4a80", BrandDeep = "#2c3866", BrandLight = "#58669f",
                         Soft = "#eef1f8", Line = "#dce1e8", Zebra = "#f6f8fc", Tint = "#c9d1f0";
    private static readonly string[] Fonts = ["Lato", "Noto Sans Tamil"];
    private static readonly TimeSpan India = TimeSpan.FromMinutes(330);   // the app shows India time (UTC + 5:30)

    /// <summary>Everything a page may send, checked before any work: an error code in plain words (ErrorCodes) or null.</summary>
    public static string? Check(ExportRequest r)
    {
        if (RowCount(r) > ExportLimits.Rows) return ErrorCodes.ExportTooLarge;   // [02-01-2027] change 061: one count (RowCount)
        var hasTable = r.Rows is not null || r.Groups is not null;
        if (!hasTable && r.Sections is not { Count: > 0 }) return ErrorCodes.InvalidInput;
        if (hasTable && r.Columns.Count == 0) return ErrorCodes.InvalidInput;
        bool Bad(List<string?> row) => row.Count != r.Columns.Count || row.Any(c => c is { Length: > ExportLimits.Cell });
        if (r.Rows?.Any(Bad) == true || r.Groups?.Any(g => g.Rows.Any(Bad)) == true) return ErrorCodes.InvalidInput;
        return null;
    }

    /// <summary>[02-01-2027] change 061: the file's rows (the table's, or every group's), for the check, the title band and the
    /// download record.</summary>
    public static int RowCount(ExportRequest r) => (r.Rows?.Count ?? 0) + (r.Groups?.Sum(g => g.Rows.Count) ?? 0);

    /// <summary>"Students-02-01-2027-1605.pdf" (the title in plain letters, India time).</summary>
    public static string FileName(ExportRequest r, DateTime atUtc)
    {
        var name = new StringBuilder();
        foreach (var ch in r.Title) name.Append(char.IsAsciiLetterOrDigit(ch) ? ch : '-');
        var slug = string.Join('-', name.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length is 0) slug = "Download";
        return $"{(slug.Length > 60 ? slug[..60] : slug)}-{(atUtc + India).ToString("dd-MM-yyyy-HHmm", CultureInfo.InvariantCulture)}.pdf";
    }

    /// <summary>The role in words, as the app writes it.</summary>
    public static string RoleName(string? role) => role switch
    {
        Roles.SuperAdmin => "Super Admin",
        Roles.GateOfficer => "Gate Officer",
        null or "" => "-",
        _ => role,
    };

    public static byte[] Build(ExportRequest r, string byName, string byRole, DateTime atUtc)
    {
        InvitationPdf.Ready();   // the licence and the fonts (Lato, Noto Sans Tamil), set up once
        var hasTable = r.Rows is not null || r.Groups is not null;
        var wide = hasTable && (r.Columns.Count > 6 || r.Columns.Sum(c => c.Width) > 7.5f);
        var count = RowCount(r);   // [02-01-2027] change 061: one count (RowCount)
        var at = (atUtc + India).ToString("dd-MM-yyyy, h:mm tt", CultureInfo.InvariantCulture).Replace("AM", "am").Replace("PM", "pm") + " IST";
        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(wide ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(22);
                page.DefaultTextStyle(t => t.FontSize(8.5f).FontColor(Ink).FontFamily(Fonts).LineHeight(1.2f));
                page.Header().Column(h =>
                {
                    h.Item().ShowOnce().Element(InvitationPdf.AppHeader);
                    h.Item().SkipOnce().Element(c => Running(c, r.Title));
                });
                page.Content().PaddingTop(10).Column(col =>
                {
                    col.Spacing(10);
                    col.Item().Element(c => TitleBand(c, r, hasTable ? count : null));
                    if (r.Filters.Count > 0) col.Item().Element(c => Chips(c, r.Filters));
                    if (r.Summary.Count > 0) col.Item().Element(c => Figures(c, r.Summary));
                    foreach (var s in r.Sections ?? []) col.Item().Element(c => Section(c, s));
                    if (hasTable) col.Item().Element(c => { if (count == 0) Nothing(c); else Table(c, r); });
                });
                page.Footer().Element(c => Footer(c, byName, byRole, at));
            });
        })
        .WithMetadata(new DocumentMetadata { Title = r.Title, Subject = r.Subtitle ?? r.Title, Author = "TN Services Education", Creator = "TN Services" })
        .GeneratePdf();
    }

    // pages 2+: the title and the service, over a hairline (the big header is on page 1 only: more rows per page)
    private static void Running(IContainer c, string title) =>
        c.BorderBottom(0.75f).BorderColor(Line).PaddingBottom(4).Row(row =>
        {
            row.RelativeItem().Text(title).FontSize(9).SemiBold().FontColor(BrandDeep);
            row.AutoItem().AlignBottom().Text("TN Services · Education").FontSize(7.5f).FontColor(Muted);
        });

    // the title band: brand gradient, the title and what it shows; on the right how many rows (none for details)
    private static void TitleBand(IContainer c, ExportRequest r, int? count) =>
        c.CornerRadius(12).BackgroundLinearGradient(0, [Color.FromHex(BrandDeep), Color.FromHex(BrandLight)]).PaddingVertical(10).PaddingHorizontal(16).Row(row =>
        {
            row.Spacing(12);
            row.RelativeItem().AlignMiddle().Column(col =>
            {
                col.Item().Text(r.Title).FontSize(15).Bold().FontColor(Colors.White);
                if (!string.IsNullOrWhiteSpace(r.Subtitle)) col.Item().PaddingTop(2).Text(r.Subtitle).FontSize(8.5f).FontColor(Tint);
            });
            if (count is { } n)
                row.AutoItem().AlignMiddle().CornerRadius(10).Background(Colors.White).PaddingVertical(5).PaddingHorizontal(12).Column(stub =>
                {
                    stub.Item().AlignCenter().Text(n.ToString("N0", CultureInfo.InvariantCulture)).FontSize(15).Bold().FontColor(BrandDeep);
                    stub.Item().AlignCenter().Text(n == 1 ? "row" : "rows").FontSize(7).SemiBold().LetterSpacing(0.1f).FontColor(Muted);
                });
        });

    // the filters in use, as chips that wrap onto more lines
    private static void Chips(IContainer c, List<ExportPair> filters) =>
        c.Inlined(i =>
        {
            i.Spacing(5);
            foreach (var f in filters)
                i.Item().CornerRadius(9).Background(Soft).Border(0.5f).BorderColor(Tint).PaddingVertical(3).PaddingHorizontal(8).Text(t =>
                {
                    t.Span(f.Label + ": ").FontSize(7.5f).FontColor(Muted);
                    t.Span(string.IsNullOrWhiteSpace(f.Value) ? "-" : f.Value).FontSize(7.5f).SemiBold().FontColor(BrandDeep);
                });
        });

    // a few figures side by side
    private static void Figures(IContainer c, List<ExportPair> items) =>
        c.Row(row =>
        {
            row.Spacing(6);
            foreach (var f in items)
                row.RelativeItem().CornerRadius(8).Border(0.75f).BorderColor(Line).PaddingVertical(5).PaddingHorizontal(8).Column(col =>
                {
                    col.Item().Text(f.Label).FontSize(7).SemiBold().LetterSpacing(0.05f).FontColor(Muted);
                    col.Item().Text(string.IsNullOrWhiteSpace(f.Value) ? "-" : f.Value).FontSize(11).Bold().FontColor(Ink);
                });
        });

    // details: a card, its title bar, then label / value pairs two to a line; kept whole on one page
    private static void Section(IContainer c, ExportSection s) =>
        c.ShowEntire().CornerRadius(10).Border(0.75f).BorderColor(Line).Column(col =>
        {
            col.Item().Background(Soft).PaddingVertical(5).PaddingHorizontal(10).Text(s.Title).FontSize(9.5f).SemiBold().FontColor(BrandDeep);
            col.Item().PaddingHorizontal(10).PaddingVertical(6).Table(t =>
            {
                t.ColumnsDefinition(d => { d.RelativeColumn(); d.RelativeColumn(); });
                foreach (var f in s.Fields)
                    t.Cell().PaddingVertical(4).PaddingRight(10).Column(cell =>
                    {
                        cell.Item().Text(f.Label).FontSize(7).SemiBold().FontColor(Muted);
                        cell.Item().Text(string.IsNullOrWhiteSpace(f.Value) ? "-" : f.Value).FontSize(9);
                    });
            });
        });

    // the table: the column header repeats on every page (Decoration); each row is shown whole (ShowEntire)
    private static void Table(IContainer c, ExportRequest r) =>
        c.Decoration(d =>
        {
            d.Before().Element(x => HeaderRow(x, r.Columns));
            d.Content().Column(rows =>
            {
                if (r.Groups is { } groups)
                    foreach (var g in groups)
                        // [02-01-2027] the group's bar heads every page its rows run onto ("continued" after the first), so a row at
                        // the top of a page still says whose it is; it never stands alone at the foot of a page (no row fits = both move on)
                        rows.Item().Decoration(gd =>
                        {
                            gd.Before().Element(x => GroupBar(x, g));
                            gd.Content().Column(k =>
                            {
                                for (var i = 0; i < g.Rows.Count; i++)
                                {
                                    var at = i;
                                    k.Item().ShowEntire().Element(x => Row(x, r.Columns, g.Rows[at], at));
                                }
                            });
                        });
                else
                    for (var i = 0; i < r.Rows!.Count; i++)
                    {
                        var at = i;
                        rows.Item().ShowEntire().Element(x => Row(x, r.Columns, r.Rows[at], at));
                    }
            });
        });

    private static void HeaderRow(IContainer c, List<ExportColumn> cols) =>
        c.CornerRadius(6).Background(BrandDeep).Row(row =>
        {
            foreach (var col in cols)
                row.RelativeItem(col.Width).PaddingVertical(5).PaddingHorizontal(5).Element(x => Align(x, col.Align))
                   .Text(col.Title).FontSize(7.5f).SemiBold().FontColor(Colors.White);
        });

    private static void Row(IContainer c, List<ExportColumn> cols, List<string?> cells, int index) =>
        c.Background(index % 2 == 1 ? Zebra : Colors.White).BorderBottom(0.5f).BorderColor(Line).Row(row =>
        {
            for (var k = 0; k < cols.Count; k++)
                row.RelativeItem(cols[k].Width).PaddingVertical(4).PaddingHorizontal(5).Element(x => Align(x, cols[k].Align)).Text(cells[k] ?? string.Empty);
        });

    // [02-01-2027] + "continued" on the pages after its first (SkipOnce: the bar repeats with its rows)
    private static void GroupBar(IContainer c, ExportGroup g) =>
        c.PaddingTop(6).Background(Soft).BorderLeft(3).BorderColor(Brand).PaddingVertical(5).PaddingHorizontal(8).Row(row =>
        {
            row.RelativeItem().Text(t =>
            {
                t.Span(g.Title).FontSize(9).SemiBold().FontColor(BrandDeep);
                if (!string.IsNullOrWhiteSpace(g.Note)) t.Span("    " + g.Note).FontSize(7.5f).FontColor(Muted);
                if (g.Rows.Count == 0) t.Span("    nothing to show").FontSize(7.5f).Italic().FontColor(Muted);
            });
            row.AutoItem().SkipOnce().AlignMiddle().Text("continued").FontSize(7.5f).Italic().FontColor(Muted);
        });

    private static IContainer Align(IContainer c, string align) => align switch
    {
        "right" => c.AlignRight(),
        "center" => c.AlignCenter(),
        _ => c.AlignLeft(),
    };

    private static void Nothing(IContainer c) =>
        c.CornerRadius(10).Border(0.75f).BorderColor(Line).Background(Soft).Padding(14).AlignCenter()
         .Text("Nothing to show: no rows match this page's tab, search and filters.").FontSize(9).FontColor(Muted);

    // every page: who downloaded it, when (India time), page x of y
    private static void Footer(IContainer c, string byName, string byRole, string at) =>
        c.BorderTop(0.75f).BorderColor(Line).PaddingTop(4).Row(row =>
        {
            row.RelativeItem().Text(t =>
            {
                t.Span("Downloaded by ").FontSize(7).FontColor(Muted);
                t.Span($"{byName} ({byRole})").FontSize(7).SemiBold().FontColor(Ink);
                t.Span($" on {at} · TN Services · Education · personal data: keep it safe").FontSize(7).FontColor(Muted);
            });
            row.AutoItem().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7).FontColor(Muted));
                t.Span("Page ");
                t.CurrentPageNumber().SemiBold().FontColor(Ink);
                t.Span(" of ");
                t.TotalPages().SemiBold().FontColor(Ink);
            });
        });
}
