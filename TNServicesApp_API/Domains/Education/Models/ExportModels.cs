using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Domains.Education.Models;

// [02-01-2027] New file (the Download feature; owner: "downloading process ... make sure it downloads the current active tab's
// data only and if the table is being searched then it must download only that filtered data only ... Download format must be
// PDF so make sure no cut off the data in between the pages"). What a page sends to POST /api/education/export/pdf: exactly the
// rows it shows (its open tab, search and filters), already in words. The API checks the page is open to the person, makes the
// PDF (Documents/ExportPdf.cs) and stamps who downloaded it and when (from the sign-in, never from the browser).

/// <summary>[02-01-2027] One file: a table (Rows), a grouped table (Groups: a constituency and its students) or details (Sections:
/// the Profile), with the filters in use and a few figures above it.</summary>
public sealed class ExportRequest
{
    /// <summary>The page it comes from: decides who may download it (that page's menu must be on for the role).</summary>
    [Required, RegularExpression("^(students|results|attendance|previous|users|constituencies|subjects|schools|profile)$")]
    public string Kind { get; set; } = string.Empty;

    [Required, StringLength(120, MinimumLength = 1)] public string Title { get; set; } = string.Empty;
    [StringLength(240)] public string? Subtitle { get; set; }

    /// <summary>What the page was showing: the tab, the search, a picked constituency ... (chips under the title).</summary>
    [MaxLength(12)] public List<ExportPair> Filters { get; set; } = [];

    /// <summary>A few figures (tiles under the title), e.g. Registrations 600.</summary>
    [MaxLength(8)] public List<ExportPair> Summary { get; set; } = [];

    [MaxLength(ExportLimits.Columns)] public List<ExportColumn> Columns { get; set; } = [];
    public List<List<string?>>? Rows { get; set; }
    [MaxLength(ExportLimits.Groups)] public List<ExportGroup>? Groups { get; set; }
    [MaxLength(12)] public List<ExportSection>? Sections { get; set; }
}

public sealed class ExportPair
{
    [Required, StringLength(60, MinimumLength = 1)] public string Label { get; set; } = string.Empty;
    [StringLength(ExportLimits.Cell)] public string? Value { get; set; }
}

/// <summary>A column: its title, where its text sits, and its share of the page width (relative).</summary>
public sealed class ExportColumn
{
    [Required, StringLength(60, MinimumLength = 1)] public string Title { get; set; } = string.Empty;
    [RegularExpression("^(left|right|center)$")] public string Align { get; set; } = "left";
    [Range(0.4, 8)] public float Width { get; set; } = 1;
}

/// <summary>A group's bar (e.g. "Rank 1 · 27 Ambattur") and its rows.</summary>
public sealed class ExportGroup
{
    [Required, StringLength(200, MinimumLength = 1)] public string Title { get; set; } = string.Empty;
    [StringLength(300)] public string? Note { get; set; }
    public List<List<string?>> Rows { get; set; } = [];
}

/// <summary>A block of details (label: value), e.g. the Profile's Contact.</summary>
public sealed class ExportSection
{
    [Required, StringLength(80, MinimumLength = 1)] public string Title { get; set; } = string.Empty;
    [MaxLength(40)] public List<ExportPair> Fields { get; set; } = [];
}

/// <summary>[02-01-2027] What one PDF takes: beyond it the request is refused in plain words (EXPORT_TOO_LARGE), never cut.</summary>
public static class ExportLimits
{
    public const int Columns = 14;
    public const int Rows = 20_000;
    public const int Groups = 2_000;
    public const int Cell = 1_000;
    public const long MaxRequestBytes = 12 * 1024 * 1024;
}
