using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Common.Http;

/// <summary>
/// Standard server-side table request sent by the front-end DataTable.
/// Every list endpoint accepts this shape so search/filter/sort/paging are
/// done IN SQL (only one page is ever loaded into memory).
/// </summary>
public sealed class PagedRequest
{
    [Range(1, int.MaxValue)] public int Page { get; set; } = 1;
    [Range(1, 200)] public int PageSize { get; set; } = 20;
    [StringLength(100)] public string? Search { get; set; }
    [MaxLength(5)] public List<SortSpec> Sort { get; set; } = [];
    [MaxLength(20)] public List<FilterSpec> Filters { get; set; } = [];
}

public sealed class SortSpec
{
    [Required, RegularExpression("^[A-Za-z][A-Za-z0-9_]{0,63}$")] public string Field { get; set; } = string.Empty;
    [RegularExpression("^(asc|desc)$")] public string Dir { get; set; } = "asc";
}

public sealed class FilterSpec
{
    [Required, RegularExpression("^[A-Za-z][A-Za-z0-9_]{0,63}$")] public string Field { get; set; } = string.Empty;
    /// <summary>text | number | date | set</summary>
    [Required, RegularExpression("^(text|number|date|set)$")] public string Type { get; set; } = "text";
    /// <summary>contains | equals | notEqual | startsWith | endsWith | lessThan | greaterThan | inRange | in</summary>
    [Required, RegularExpression("^(contains|notContains|equals|notEqual|startsWith|endsWith|lessThan|lessThanOrEqual|greaterThan|greaterThanOrEqual|inRange|in|blank|notBlank)$")]
    public string Op { get; set; } = "contains";
    [StringLength(200)] public string? Value { get; set; }
    [StringLength(200)] public string? ValueTo { get; set; }
    [MaxLength(100)] public List<string>? Values { get; set; }
}

public sealed class PagedResult<T>
{
    public required IReadOnlyList<T> Rows { get; init; }
    public required int Total { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
}
