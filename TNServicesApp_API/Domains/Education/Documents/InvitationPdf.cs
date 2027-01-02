using System.Globalization;
using System.Security.Cryptography;
using QuestPDF.Drawing;   // [25-12-2026] FontManager: the bundled fonts
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TNServicesApp_API.Common.Mail;   // [01-01-2027] change 055: MailPlace (when and where, shared with the mails)

namespace TNServicesApp_API.Domains.Education.Documents;

// [25-12-2026] New file (change 034; owner: "sending mail with students details and family members details with clear details
// properly. This pdf will be used for their entrance verification on the students side to follow and get in the ceremony
// verification purpose"). What TNS_SP_Invitations confirm-data / pdf-data answer, and the invitation PDF made from it.

/// <summary>[25-12-2026] TNS_SP_Invitations confirm-data / pdf-data: everything the PDF shows, who gets it, and the version it was made from.
/// [25-12-2026] change 035: + FamilyTo (confirm-data: the family member with the checked e-mail, who gets their own mail) and
/// ConfirmedAt (pdf-data: when it was confirmed, so a downloaded copy matches the mailed one); Version only in confirm-data.</summary>
public sealed record InvitationData(string? Version, string? PassCode, int ToUserId, InvitationEvent Event, InvitationTo To, string ActorName,
                                    InvitationStudent Student, InvitationMember[] Family, InvitationFamilyTo? FamilyTo = null,
                                    DateTimeOffset? ConfirmedAt = null);
// [01-01-2027] change 055: + when and where (none until set in Settings > Ceremonies)
public sealed record InvitationEvent(string Title, int Year, DateOnly? CeremonyDate = null, TimeOnly? ReportingTime = null, string? VenueName = null,
                                    string? VenueAddress = null);
public sealed record InvitationTo(string Name, int RoleId);
public sealed record InvitationFamilyTo(string Name, string Email);   // [25-12-2026] change 035
public sealed record InvitationStudent(string Name, string RegisterNo, int Standard, DateOnly? DateOfBirth, string? Gender, string? AadhaarLast4,
                                       string SchoolCode, string SchoolName, int ConstituencyNumber, string ConstituencyName, int Rank, int Total,
                                       int MaxTotal, string? PhotoKey);
public sealed record InvitationMember(string Name, string Relation, string? Gender, string AadhaarLast4, string? PhotoKey);

/// <summary>[25-12-2026] Change 038: TNS_SP_SchoolStaff confirm-data / pdf-data, a Selected school's staff invitation (one PDF for everyone who
/// comes, one pass code): the school, the staff (the Staff login first when it comes), who gets it, the member's copy (MemberTo,
/// confirm-data only, none when only the Staff login comes), when it was confirmed (pdf-data).</summary>
public sealed record StaffInvitationData(string? Version, string? PassCode, int ToUserId, InvitationEvent Event, InvitationTo To, string ActorName,
                                         InvitationSchool School, InvitationStaff[] Staff, InvitationFamilyTo? MemberTo = null,
                                         DateTimeOffset? ConfirmedAt = null);
public sealed record InvitationSchool(string Code, string Name, string? Address, string? Pincode, int ConstituencyNumber, string ConstituencyName,
                                      int SelectedStudents);
public sealed record InvitationStaff(string Name, string Designation, string? Gender, string? AadhaarLast4, string? PhotoKey, bool Login);


/// <summary>
/// [25-12-2026] The final invitation as a PDF (QuestPDF, free Community licence) for the family to print or keep on a phone: it
/// opens without internet, so the gate can check it when the network is down. The pass code, the student (photo, register no.,
/// school, rank), every family member who comes (photo, name, relation, gender, the last 4 Aadhaar digits; no phone numbers, as on
/// the Gate Officer's screen), a tick box per person for the gate team, and the gate rules. Never a full Aadhaar number.
/// Fonts: Lato (comes with QuestPDF) and Noto Sans Tamil for Tamil names, both inside the API (Fonts/, embedded), so the PDF is
/// the same on every computer.
/// [25-12-2026] Was "Lato, Nirmala UI, Noto Sans Tamil" from the computer: QuestPDF 2026.9 uses no system fonts and stops at a
/// missing one, so the first Confirm invitation answered 500 (nothing was saved or sent).
/// [25-12-2026] change 035, new design (owner: "impress me with pdf design which downloaded through mail"): a ticket-like header
/// (brand gradient, the pass code on a white stub with how many people it admits), the student card with pills (Selected, rank,
/// standard) and fact tiles, numbered family cards with a tick box each, the gate rules as numbered steps; the rules box never
/// splits across pages; up to 8 family members fit on one A4 page.
/// [25-12-2026] + the app's own header on top of every page (owner: "App header on the PDF"): the TN emblem, GOVERNMENT OF TAMIL
/// NADU, "General Services and Support System" in the app's font and colours, the Chief Minister's photo and the red / yellow line
/// (pictures and font embedded: Images/, Fonts/). Spacing trimmed so 5-8 family members and the gate rules still fit on one page,
/// even with two-line or Tamil names (checked with 5, 8, 8 long names, 10).
/// </summary>
public static class InvitationPdf
{
    // the app's palette (docs/EDUCATION_WORKING_FLOW.txt, design reference; [26-12-2026] file renamed): ink, muted text, brand blues, soft surface, lines, the success green
    private const string Ink = "#1b2430", Muted = "#5f6a7c", Brand = "#3c4a80", BrandDeep = "#2c3866", BrandLight = "#58669f",
                         Soft = "#eef1f8", Line = "#dce1e8", Green = "#1f7a4d", Tint = "#c9d1f0";
    private static readonly string[] Fonts = ["Lato", "Noto Sans Tamil"];   // [25-12-2026] both bundled (was + Nirmala UI from Windows)
    private const string PassLetters = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";   // no 0 / O, 1 / I / L (agreed design, rule 41)

    // [25-12-2026] the app header on top of every page (owner: "App header on the PDF"): its two pictures, embedded in the API
    // (Images/: the app's public/tnlogo-128.png, and public/cm.jpg cut to the square its round frame shows), read once and
    // reused by every PDF; the title in the app's font (Bruno Ace SC, Fonts/) and colours (index.css --title-accent-gradient)
    private static readonly Image Emblem = Embedded("Images.tnlogo-128.png"), Leader = Embedded("Images.cm-square.jpg");
    private const string AppTitle = "General Services and Support System", TitleFont = "Bruno Ace SC", TitleEdge = "#596e0c1c";
    private static readonly string[] TitleColours = Gradient(AppTitle.Length, [(0f, "#7a0f1f"), (0.24f, "#b3152b"), (0.5f, "#e9a800"), (0.76f, "#b3152b"), (1f, "#7a0f1f")]);
    // the hairlines beside GOVERNMENT OF TAMIL NADU: fading in, a small diamond at the inner end (the app's --border-strong)
    private const string HairLeft = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 4"><defs><linearGradient id="h"><stop offset="0" stop-color="#8a94a6" stop-opacity="0"/><stop offset="1" stop-color="#8a94a6"/></linearGradient></defs><rect x="0" y="1.65" width="37" height="0.7" fill="url(#h)"/><polygon points="38,0.4 39.6,2 38,3.6 36.4,2" fill="#8a94a6"/></svg>""";
    private const string HairRight = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 4"><defs><linearGradient id="h" x1="1" x2="0"><stop offset="0" stop-color="#8a94a6" stop-opacity="0"/><stop offset="1" stop-color="#8a94a6"/></linearGradient></defs><rect x="3" y="1.65" width="37" height="0.7" fill="url(#h)"/><polygon points="2,0.4 3.6,2 2,3.6 0.4,2" fill="#8a94a6"/></svg>""";

    static InvitationPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;   // free: annual gross revenue under 1 million USD
        // [25-12-2026] a letter no bundled font has (another script) prints as a box but never stops an invitation
        // (was CheckIfAllTextGlyphsAreAvailable, renamed in QuestPDF 2026)
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
        // [25-12-2026] the Tamil fonts embedded in the API (the project file names them Fonts.<file>.ttf)
        var api = typeof(InvitationPdf).Assembly;
        foreach (var font in api.GetManifestResourceNames().Where(n => n.StartsWith("Fonts.", StringComparison.Ordinal)))
            FontManager.RegisterFontFromEmbeddedResource(api, font);
    }

    /// <summary>[02-01-2027] The Download feature (ExportPdf): calling it runs the setup above once (licence, fonts) before another
    /// document is made with the same fonts and header.</summary>
    internal static void Ready() { }

    /// <summary>A new pass code: 8 random letters / digits that can't be mixed up (TNS_SP_Invitations keeps it unique).</summary>
    public static string NewPassCode() => RandomNumberGenerator.GetString(PassLetters, 8);

    /// <summary>"K7P4M2QX" -> "K7P4-M2QX" (easier to read out and type).</summary>
    public static string Show(string passCode) => $"{passCode[..4]}-{passCode[4..]}";

    /// <summary>[25-12-2026] change 035: "Ceremony 2026" (was "Ceremony 2026 (2026)": the year only when the title lacks it).</summary>
    public static string Ceremony(InvitationEvent e) =>
        e.Title.Contains(e.Year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) ? e.Title : $"{e.Title} {e.Year}";

    /// <summary>[01-01-2027] Change 055: when and where in words, for the PDF and the mails ("Saturday, 31 January 2027", "9:30 am");
    /// none until the date is set (confirming needs all four: TNS_SP_Lists CEREMONY_DETAILS_NEEDED).</summary>
    public static MailPlace? Place(InvitationEvent e) =>
        e.CeremonyDate is not { } day ? null
            : new MailPlace(day.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture),
                            e.ReportingTime?.ToString("h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant() ?? "Not fixed yet",
                            e.VenueName ?? "Not fixed yet", e.VenueAddress);

    /// <summary>[25-12-2026] change 035: one file name for the mails and the download.</summary>
    public static string FileName(InvitationStudent s) => $"Invitation-{s.RegisterNo}.pdf";

    /// <summary>[25-12-2026] change 038: a school's staff invitation file, for the mails and the download.</summary>
    public static string FileName(InvitationSchool s) => $"Staff-invitation-{s.Code}.pdf";

    // [25-12-2026] change 038: the student's invitation through the shared page (Page); the look is unchanged
    public static byte[] Build(InvitationData d, string passCode, IReadOnlyDictionary<string, byte[]> photos, DateTime atUtc) =>
        Page($"Final ceremony invitation: {d.Student.Name}", "Final ceremony invitation", d.Event, passCode, d.Family.Length + 1, d.ActorName, d.To, atUtc, col =>
        {
            col.Item().Element(c => Student(c, d.Student, photos));
            col.Item().Element(c => People(c, "Family members who come", "No family members come with the student.",
                d.Family.Select(m => new PdfPerson(m.Name, m.Gender is null ? m.Relation : $"{m.Relation} · {m.Gender}", m.AadhaarLast4, m.PhotoKey)).ToArray(), photos));
            col.Item().Element(c => GateRules(c, passCode, d.Family.Length + 1, "the student and the family members"));
        });

    /// <summary>[25-12-2026] Change 038 (owner: "the same procedure for staff members who are all coming for ceremony like students and
    /// family members we did. Like sending mail and downloading the pdf"): a Selected school's staff invitation in the same design:
    /// the ticket with the pass code and how many it admits, the school card (Selected, its Selected students), a numbered card per
    /// person (the Staff login first: photo, name, designation and gender, last 4 Aadhaar digits, a tick box), the gate rules.</summary>
    public static byte[] BuildStaff(StaffInvitationData d, string passCode, IReadOnlyDictionary<string, byte[]> photos, DateTime atUtc) =>
        Page($"School staff invitation: {d.School.Name}", "School staff invitation", d.Event, passCode, d.Staff.Length, d.ActorName, d.To, atUtc, col =>
        {
            col.Item().Element(c => School(c, d.School));
            col.Item().Element(c => People(c, "School staff who come", "Nobody from the school's staff comes.",
                d.Staff.Select(s => new PdfPerson(s.Name, s.Gender is null ? s.Designation : $"{s.Designation} · {s.Gender}", s.AadhaarLast4, s.PhotoKey)).ToArray(), photos));
            col.Item().Element(c => GateRules(c, passCode, d.Staff.Length, "the school's staff"));
        });

    /// <summary>[25-12-2026] Change 038 (was the body of Build): one A4 page frame for every invitation: the app header and the ticket
    /// on top, the content, the footer (who confirmed it, to whom, page numbers).</summary>
    private static byte[] Page(string fileTitle, string title, InvitationEvent e, string passCode, int people, string actorName, InvitationTo to,
                               DateTime atUtc, Action<ColumnDescriptor> content) =>
        Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(t => t.FontSize(9.5f).FontColor(Ink).FontFamily(Fonts));
                // [25-12-2026] the app header first (owner: "App header on the PDF"), then the invitation ticket (was the ticket only)
                page.Header().Column(col =>
                {
                    col.Item().Element(AppHeader);
                    col.Item().PaddingTop(8).Element(c => Header(c, title, e, passCode, people));
                });
                // [25-12-2026] 10 / 10 (was 12 / 12): with the app header, 5-8 family members and the gate rules still fit on one page
                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Spacing(10);
                    content(col);
                });
                page.Footer().Element(c => Footer(c, actorName, to, atUtc));
            });
        })
        .WithMetadata(new DocumentMetadata { Title = fileTitle, Subject = Ceremony(e), Author = "TN Services Education", Creator = "TN Services" })   // [25-12-2026] 035: the file's properties
        .GeneratePdf();

    /// <summary>[25-12-2026] The app's own header (owner: "i couldn't see the header for this download invitation pdf file", then
    /// "App header on the PDF"), as the app shows it: the emblem, GOVERNMENT OF TAMIL NADU between two diamond-tipped hairlines,
    /// the title in the app's font with its maroon -> golden-yellow -> maroon colours and 1px maroon edge, the Chief Minister's
    /// photo, and the red / yellow line under it. A soft band: light blue at the left, light rose at the right.</summary>
    // [02-01-2027] internal (was private): the Download feature's PDFs (ExportPdf) open with the same header
    internal static void AppHeader(IContainer c) =>
        c.CornerRadius(14).BackgroundLinearGradient(0, [Color.FromHex("#eef0fd"), Color.FromHex("#f7f8fb"), Color.FromHex("#fbf3f5")]).Column(col =>
        {
            col.Item().PaddingVertical(6).PaddingHorizontal(14).Row(row =>
            {
                row.Spacing(10);
                row.ConstantItem(40).Element(x => Medallion(x, Emblem, round: false));
                row.RelativeItem().AlignMiddle().Column(mid =>
                {
                    mid.Item().AlignCenter().Row(r =>
                    {
                        r.AutoItem().AlignMiddle().Width(40).Height(4).Svg(HairLeft);
                        r.AutoItem().PaddingHorizontal(7).Text("GOVERNMENT OF TAMIL NADU").FontSize(8).SemiBold().LetterSpacing(0.28f).FontColor("#4a5468");
                        r.AutoItem().AlignMiddle().Width(40).Height(4).Svg(HairRight);
                    });
                    // one line always (shrinks to fit); the edge layer is the same letters, 0.7 pt lower, in a soft maroon
                    mid.Item().PaddingTop(4).Height(18).ScaleToFit().AlignCenter().AlignMiddle().Layers(l =>
                    {
                        l.Layer().OffsetY(0.7f).Text(t => Title(t, _ => TitleEdge));
                        l.PrimaryLayer().Text(t => Title(t, i => TitleColours[i]));
                    });
                });
                row.ConstantItem(40).Element(x => Medallion(x, Leader, round: true));
            });
            col.Item().Height(2).BackgroundLinearGradient(0, [Color.FromHex("#008b0f1f"), Color.FromHex("#8b0f1f"), Color.FromHex("#b3152b"), Color.FromHex("#f5b800"),
                                                               Color.FromHex("#b3152b"), Color.FromHex("#8b0f1f"), Color.FromHex("#008b0f1f")]);
        });

    // [25-12-2026] the title letter by letter, each in its own colour (a PDF has no gradient text): the same spans in both layers
    private static void Title(TextDescriptor t, Func<int, string> colour)
    {
        t.DefaultTextStyle(s => s.FontFamily(TitleFont).FontSize(14));
        for (var i = 0; i < AppTitle.Length; i++) t.Span(AppTitle[i].ToString()).FontColor(colour(i));
    }

    // [25-12-2026] the app header's round frame: a white disc with a soft shadow, the picture inside at 80% (the photo cut round)
    private static void Medallion(IContainer c, Image picture, bool round)
    {
        c = c.Width(40).Height(40).CornerRadius(20).Shadow(new BoxShadowStyle { Color = Color.FromHex("#381b2430"), Blur = 6, OffsetY = 1.5f })
             .Background(Colors.White).Padding(4);
        (round ? c.CornerRadius(16) : c).Image(picture).FitArea();
    }

    // [25-12-2026] one colour per letter along the gradient stops (worked out once, when the API starts)
    private static string[] Gradient(int count, (float At, string Hex)[] stops)
    {
        var colours = new string[count];
        for (var i = 0; i < count; i++)
        {
            var at = (i + 0.5f) / count;
            var k = 1;
            while (stops[k].At < at) k++;
            colours[i] = Mix(stops[k - 1].Hex, stops[k].Hex, (at - stops[k - 1].At) / (stops[k].At - stops[k - 1].At));
        }
        return colours;
    }

    private static string Mix(string a, string b, float f)
    {
        int Channel(int at) => (int)MathF.Round(Convert.ToInt32(a[at..(at + 2)], 16) * (1 - f) + Convert.ToInt32(b[at..(at + 2)], 16) * f);
        return string.Create(CultureInfo.InvariantCulture, $"#{Channel(1):x2}{Channel(3):x2}{Channel(5):x2}");
    }

    // [25-12-2026] a picture inside the API (the project file names them Images.<file>)
    private static Image Embedded(string name)
    {
        using var file = typeof(InvitationPdf).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The API is missing {name}");
        return Image.FromStream(file);
    }

    /// <summary>The ticket: brand gradient, the title, and the pass code on a white stub with how many people it admits.
    /// [25-12-2026] change 038: the title and the count given (a student's invitation or a school's staff invitation).</summary>
    private static void Header(IContainer c, string title, InvitationEvent e, string passCode, int people)
    {
        // [25-12-2026] padding 11 / stub 8 (was 14 / 10): room for the app header above it, the look unchanged
        // [01-01-2027] change 055: padding 9 (was 11) with when and where: 8 family members and the gate rules stay on one page
        var place = Place(e);
        c.CornerRadius(14).BackgroundLinearGradient(0, [Color.FromHex(BrandDeep), Color.FromHex(BrandLight)]).PaddingVertical(place is null ? 11 : 9).PaddingHorizontal(18).Row(row =>
        {
            row.Spacing(14);
            row.RelativeItem().AlignMiddle().Column(col =>
            {
                col.Item().Text("TN SERVICES  ·  EDUCATION").FontSize(8).Bold().LetterSpacing(0.14f).FontColor(Tint);
                col.Item().PaddingTop(4).Text(title).FontSize(22).Bold().FontColor(Colors.White);   // [25-12-2026] 038: was "Final ceremony invitation"
                col.Item().PaddingTop(1).Text(Ceremony(e)).FontSize(11.5f).FontColor("#e3e8fb");
                // [01-01-2027] change 055: when and where in the ticket, on every page (was only this gate note, which the gate rules
                // also say; kept while the date isn't set). In the ticket, not a band under it: 8 family members and the gate rules
                // still fit on one page
                if (place is { } p)
                {
                    col.Item().PaddingTop(5).Row(r =>
                    {
                        r.AutoItem().Element(x => Glyph(x, CalendarIcon));
                        r.AutoItem().PaddingLeft(5).Text(p.Date).FontSize(8.5f).SemiBold().FontColor(Colors.White);
                        r.AutoItem().PaddingLeft(14).Element(x => Glyph(x, ClockIcon));
                        r.AutoItem().PaddingLeft(5).Text($"Report by {p.Time}").FontSize(8.5f).SemiBold().FontColor(Colors.White);
                    });
                    col.Item().PaddingTop(1).Row(r =>
                    {
                        r.AutoItem().Element(x => Glyph(x, PinIcon));
                        r.RelativeItem().PaddingLeft(5).Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontSize(8.5f).FontColor(Tint));   // the size of the gate note it replaced
                            t.Span(p.Venue).SemiBold().FontColor(Colors.White);
                            if (p.Address is { } a) t.Span($", {a}");
                        });
                    });
                }
                else col.Item().PaddingTop(9).Text("Show this invitation with the original Aadhaar cards at the ceremony gate.").FontSize(8.5f).FontColor(Tint);
            });
            row.ConstantItem(186).AlignMiddle().Background(Colors.White).CornerRadius(12).PaddingVertical(8).PaddingHorizontal(10).Column(col =>
            {
                col.Item().AlignCenter().Text("PASS CODE").FontSize(7.5f).Bold().LetterSpacing(0.16f).FontColor(Muted);
                // one line always: wide letters (W, M) shrink to fit instead of wrapping (a wrapped code made the header taller)
                col.Item().PaddingTop(2).Height(28).ScaleToFit().AlignCenter().AlignMiddle().Text(Show(passCode)).FontSize(23).Bold().LetterSpacing(0.04f).FontColor(BrandDeep);
                col.Item().PaddingTop(5).LineHorizontal(0.8f).LineColor(Line).LineDashPattern([3f, 2f]);
                col.Item().PaddingTop(4).AlignCenter().Text($"Admits {people} {(people == 1 ? "person" : "people")}").FontSize(8.5f).Bold().FontColor(Green);
            });
        });
    }

    /// <summary>[01-01-2027] Change 055: a small line icon in the ticket (when and where), in its light tint.</summary>
    private static void Glyph(IContainer c, string icon) => c.PaddingTop(1).Width(9).Height(9).Svg(Icon(icon, Tint));

    /// <summary>The student: square photo, pills (Selected, rank, standard), name, register no. and the fact tiles; a tick box.</summary>
    private static void Student(IContainer c, InvitationStudent s, IReadOnlyDictionary<string, byte[]> photos) =>
        // [25-12-2026] padding 12, photo 108 (was 14 / 116): room for the app header; 108 = the height of the details beside it
        c.Border(1).BorderColor(Line).CornerRadius(14).Padding(12).Row(row =>
        {
            row.Spacing(16);
            row.ConstantItem(108).Height(108).Element(p => Photo(p, s.PhotoKey, s.Name, photos, 30, 10));
            row.RelativeItem().Column(col =>
            {
                col.Item().Row(r =>
                {
                    r.AutoItem().Element(x => Pill(x, "SELECTED", Green));
                    r.AutoItem().PaddingLeft(5).Element(x => Pill(x, $"RANK {s.Rank}", Brand));
                    r.AutoItem().PaddingLeft(5).Element(x => Pill(x, $"{s.Standard}TH STANDARD", BrandLight));
                    r.RelativeItem().AlignRight().AlignMiddle().Element(Tick);
                });
                col.Item().PaddingTop(6).Text(s.Name).FontSize(19).Bold();
                col.Item().Text($"Register no. {s.RegisterNo}").FontSize(10).FontColor(Muted);
                col.Item().PaddingTop(8).Table(table =>
                {
                    // two rows of four (was three of three): the gate rules fit on page 1 with up to 8 family members
                    table.ColumnsDefinition(cd => { for (var i = 0; i < 4; i++) cd.RelativeColumn(); });
                    table.Cell().ColumnSpan(3).Element(x => Fact(x, "School", $"{s.SchoolCode} {s.SchoolName}"));
                    table.Cell().Element(x => Fact(x, "Aadhaar", s.AadhaarLast4 is { } a ? Aadhaar(a) : "Not given"));
                    table.Cell().Element(x => Fact(x, "Ranked in", $"{s.ConstituencyNumber} {s.ConstituencyName}"));
                    table.Cell().Element(x => Fact(x, "Result", string.Create(CultureInfo.InvariantCulture, $"{s.Total} / {s.MaxTotal} ({s.Total * 100m / s.MaxTotal:0.00}%)")));
                    table.Cell().Element(x => Fact(x, "Date of birth", s.DateOfBirth?.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) ?? "-"));
                    table.Cell().Element(x => Fact(x, "Gender", s.Gender ?? "-"));
                });
            });
        });

    /// <summary>[25-12-2026] Change 038: one person card of the PDF (a family member, a school's staff member).</summary>
    private sealed record PdfPerson(string Name, string Line, string? AadhaarLast4, string? PhotoKey);

    /// <summary>Numbered cards, 4 a row: photo, name with a tick box, relation and gender, the last 4 Aadhaar digits.
    /// [25-12-2026] change 038: any people with their heading (was the family only): family members, a school's staff.</summary>
    private static void People(IContainer c, string heading, string none, PdfPerson[] family, IReadOnlyDictionary<string, byte[]> photos) =>
        c.Column(col =>
        {
            col.Item().PaddingBottom(6).Row(r =>
            {
                r.AutoItem().AlignMiddle().Width(14).Height(14).Svg(Icon(UsersIcon, Brand));
                r.AutoItem().AlignMiddle().PaddingLeft(6).Text(heading).FontSize(12.5f).Bold();
                r.AutoItem().AlignMiddle().PaddingLeft(6).Element(x => Pill(x, family.Length.ToString(CultureInfo.InvariantCulture), Brand));
                r.RelativeItem().AlignMiddle().AlignRight().Text("Gate team: tick each person at entry").FontSize(8).FontColor(Muted);
            });
            if (family.Length == 0)
            {
                col.Item().Border(1).BorderColor(Line).CornerRadius(12).Padding(12).Text(none).FontColor(Muted);
                return;
            }
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(cd => { for (var i = 0; i < 4; i++) cd.RelativeColumn(); });
                for (var i = 0; i < family.Length; i++)
                {
                    var m = family[i];
                    var n = (i + 1).ToString(CultureInfo.InvariantCulture);
                    table.Cell().Padding(4).ShowEntire().Border(1).BorderColor(Line).CornerRadius(12).Padding(7).Column(card =>
                    {
                        card.Item().Height(70).Layers(l =>   // [25-12-2026] 70 (was 84): room for the app header; the face stays clear
                        {
                            l.PrimaryLayer().Element(p => Photo(p, m.PhotoKey, m.Name, photos, 24, 8));
                            l.Layer().AlignTop().AlignLeft().Padding(4).Width(17).Height(17).Background(BrandDeep).CornerRadius(8.5f)
                             .AlignCenter().AlignMiddle().Text(n).FontSize(8).Bold().FontColor(Colors.White);
                        });
                        card.Item().PaddingTop(6).Row(r =>
                        {
                            r.RelativeItem().Text(m.Name).FontSize(10.5f).Bold();
                            r.AutoItem().PaddingLeft(4).PaddingTop(1).Element(Tick);
                        });
                        card.Item().PaddingTop(1).Text(m.Line).FontSize(9).Bold().FontColor(Brand);   // [25-12-2026] 038: the line made by the caller
                        card.Item().PaddingTop(2).Text(m.AadhaarLast4 is { } a ? $"Aadhaar {Aadhaar(a)}" : "Aadhaar not given").FontSize(8.5f).FontColor(Muted);
                    });
                }
            });
        });

    /// <summary>ShowEntire: the box never splits across pages; with no room left it moves to the next page whole.
    /// [25-12-2026] change 038: who may enter, in words (the student and the family / the school's staff).</summary>
    private static void GateRules(IContainer c, string passCode, int people, string who) =>
        // [25-12-2026] padding 12, title gap 6, rule gap 3 (were 14 / 8 / 4): with the app header, 5-8 family members and these
        // rules fit on one page with room to spare (a two-line name, a Tamil name)
        c.ShowEntire().Background(Soft).CornerRadius(14).Padding(12).Column(col =>
        {
            col.Item().Row(r =>
            {
                r.AutoItem().AlignMiddle().Width(15).Height(15).Svg(Icon(ShieldIcon, Brand));
                r.AutoItem().AlignMiddle().PaddingLeft(7).Text("At the ceremony gate").FontSize(12.5f).Bold();
            });
            col.Item().PaddingTop(6).Table(table =>
            {
                table.ColumnsDefinition(cd => { cd.RelativeColumn(); cd.RelativeColumn(); });
                Rule(table, "1", t => t.Span("Bring this invitation, printed or saved on a phone: it opens without internet."));
                Rule(table, "2", t => t.Span("Every person brings their original Aadhaar card: the gate team matches each face with the photo and the last 4 digits."));
                Rule(table, "3", t => t.Span($"Only the {people} {(people == 1 ? "person" : "people")} named here may enter: {who}."));
                // [25-12-2026] the code first (was at the end, where "J58S-T32P" broke over two lines at its dash)
                Rule(table, "4", t => { t.Span("The pass code "); t.Span(Show(passCode)).Bold().FontColor(BrandDeep); t.Span(": tell it to the gate team if they ask."); });
            });
        });

    private static void Rule(TableDescriptor table, string n, Action<TextDescriptor> text) =>
        table.Cell().PaddingVertical(3).PaddingRight(12).Row(r =>
        {
            r.ConstantItem(18).Height(18).Background(Brand).CornerRadius(9).AlignCenter().AlignMiddle().Text(n).FontSize(8.5f).Bold().FontColor(Colors.White);
            r.RelativeItem().PaddingLeft(8).AlignMiddle().Text(text);
        });

    // [25-12-2026] change 038: who confirmed it and to whom given (was the whole InvitationData)
    private static void Footer(IContainer c, string actorName, InvitationTo to, DateTime atUtc) =>
        c.BorderTop(1).BorderColor(Line).PaddingTop(6).Row(row =>
        {
            var when = TimeZoneInfo.ConvertTimeFromUtc(atUtc, India).ToString("dd-MM-yyyy, hh:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();
            row.RelativeItem().Column(col =>
            {
                col.Item().Text($"Confirmed {when} by {actorName} · sent to {to.Name} ({(to.RoleId == 4 ? "Coordinator" : "Staff")})")
                   .FontSize(7.5f).FontColor(Muted);
                col.Item().Text("Valid only with the pass code above and the original Aadhaar cards. Please don't share it with others.")
                   .FontSize(7.5f).FontColor(Muted);
            });
            row.ConstantItem(70).AlignRight().AlignBottom().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Muted));
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        });

    /// <summary>[25-12-2026] Change 038: the school of a staff invitation: pills (Selected school, its Selected students), the name,
    /// the school code, the address and the constituency (no tick box: the people are ticked on their cards).</summary>
    private static void School(IContainer c, InvitationSchool s) =>
        c.Border(1).BorderColor(Line).CornerRadius(14).Padding(12).Column(col =>
        {
            col.Item().Row(r =>
            {
                r.AutoItem().Element(x => Pill(x, "SELECTED SCHOOL", Green));
                r.AutoItem().PaddingLeft(5).Element(x => Pill(x, $"{s.SelectedStudents} SELECTED {(s.SelectedStudents == 1 ? "STUDENT" : "STUDENTS")}", Brand));
            });
            col.Item().PaddingTop(6).Text(s.Name).FontSize(19).Bold();
            col.Item().Text($"School code {s.Code}").FontSize(10).FontColor(Muted);
            col.Item().PaddingTop(8).Table(table =>
            {
                table.ColumnsDefinition(cd => { for (var i = 0; i < 4; i++) cd.RelativeColumn(); });
                table.Cell().ColumnSpan(3).Element(x => Fact(x, "Address", string.Join(", ", new[] { s.Address, s.Pincode }.Where(p => !string.IsNullOrWhiteSpace(p)))));
                table.Cell().Element(x => Fact(x, "Constituency", $"{s.ConstituencyNumber} {s.ConstituencyName}"));
            });
        });

    /// <summary>A small solid tag, white letters (as the app's Pill).</summary>
    private static void Pill(IContainer c, string text, string color) =>
        c.Background(color).CornerRadius(7).PaddingVertical(2).PaddingHorizontal(7).Text(text).FontSize(7.5f).Bold().LetterSpacing(0.06f).FontColor(Colors.White);

    /// <summary>A label over its value.</summary>
    private static void Fact(IContainer c, string label, string value) =>
        c.PaddingBottom(6).PaddingRight(8).Column(col =>
        {
            col.Item().Text(label.ToUpperInvariant()).FontSize(7).Bold().LetterSpacing(0.1f).FontColor(Muted);
            col.Item().Text(value).FontSize(10).Bold();
        });

    /// <summary>The empty box the gate team ticks on paper.</summary>
    private static void Tick(IContainer c) => c.Width(11).Height(11).Border(1).BorderColor(Muted).CornerRadius(2);

    /// <summary>The person's photo kept in its shape inside the box; no photo: their initials.</summary>
    private static void Photo(IContainer c, string? key, string name, IReadOnlyDictionary<string, byte[]> photos, float initialsSize, float radius)
    {
        c = c.CornerRadius(radius).Background(Soft).Border(1).BorderColor(Line);
        if (key is not null && photos.TryGetValue(key, out var bytes)) c.AlignCenter().AlignMiddle().Image(bytes).FitArea();
        else c.AlignCenter().AlignMiddle().Text(Initials(name)).FontSize(initialsSize).Bold().FontColor(Brand);
    }

    // [25-12-2026] change 035: two line icons (Lucide, ISC licence: the app's icon set) as SVG, in the brand colour
    private const string UsersIcon = """<path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M22 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>""";
    private const string ShieldIcon = """<path d="M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z"/><path d="m9 12 2 2 4-4"/>""";

    // [01-01-2027] change 055: calendar, clock and map pin (Lucide, ISC licence) for when and where
    private const string CalendarIcon = """<path d="M8 2v4"/><path d="M16 2v4"/><rect width="18" height="18" x="3" y="4" rx="2"/><path d="M3 10h18"/>""";
    private const string ClockIcon = """<circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/>""";
    private const string PinIcon = """<path d="M20 10c0 4.993-5.539 10.193-7.399 11.799a1 1 0 0 1-1.202 0C9.539 20.193 4 14.993 4 10a8 8 0 0 1 16 0"/><circle cx="12" cy="10" r="3"/>""";

    private static string Icon(string paths, string color) =>
        $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="{color}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">{paths}</svg>""";

    private static string Initials(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));

    private static string Aadhaar(string last4) => $"XXXX XXXX {last4}";

    private static readonly TimeZoneInfo India = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
}
