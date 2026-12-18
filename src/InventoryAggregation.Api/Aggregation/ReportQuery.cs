namespace InventoryAggregation.Api.Aggregation;

using System.Globalization;

/// <summary>The field the category list can be sorted by.</summary>
public enum QuerySortField
{
    /// <summary>Alphabetically by category name (the default).</summary>
    Category,

    /// <summary>By total inventory value.</summary>
    Value,

    /// <summary>By number of available records.</summary>
    Count,

    /// <summary>By the update time of each category's most recently updated record.</summary>
    Updated,
}

/// <summary>Optional filtering and sorting criteria applied when aggregating inventory records.</summary>
/// <param name="Category">Only this category (case-insensitive), or <see langword="null"/> for all.</param>
/// <param name="MinValue">Optional minimum <c>TotalInventoryValue</c> threshold for returned categories.</param>
/// <param name="IncludeZero">When <c>true</c>, includes records with zero quantity in category aggregations.</param>
/// <param name="SortBy">The <see cref="QuerySortField"/> field. Ties are broken by category name so the order is always deterministic.</param>
public sealed record ReportQuery(
    string? Category = null,
    decimal? MinValue = null,
    bool IncludeZero = false,
    QuerySortField? SortBy = QuerySortField.Category)
{
    /// <summary>Gets a canonical text form of the query, used to vary the response ETag.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{Category?.ToUpperInvariant()}|{MinValue}|{IncludeZero}|{SortBy}");
}