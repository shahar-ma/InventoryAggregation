namespace InventoryAggregation.Tests.Support;

using System.Text.Json;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Api.Endpoints;
using InventoryAggregation.Api.Inventory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Contains Test data objects.
/// </summary>
internal static class TestData
{
    /// <summary>
    /// Category Url.
    /// </summary>
    public static readonly Uri CategoryRoute = new(InventoryEndpoints.CategoriesRoute, UriKind.Relative);

    /// <summary>
    /// Base line date time.
    /// </summary>
    public static readonly DateTimeOffset T0 = new(2026, 10, 15, 12, 30, 0, TimeSpan.Zero);

    /// <summary>Gets Json Serializer Web Options.</summary>
    public static readonly JsonSerializerOptions JsonSerializerWebOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Gets a sample single-page JSON payload containing one item record.
    /// </summary>
    public static string SinglePageJson => PageJson(1, 25, 1, 1, RecordJson(1001));

    /// <summary>A fully consistent view of a dataset of <paramref name="total"/> records (ids 1..total) at the given page.</summary>
    /// <param name="total">Total number of records across the full dataset.</param>
    /// <param name="pageSize">Page size used to partition the dataset.</param>
    /// <param name="page">The one-based page number to materialize.</param>
    /// <returns>An <see cref="InventoryPage"/> containing the slice of records for <paramref name="page"/>.</returns>
    public static InventoryPage DatasetPage(int total, int pageSize, int page)
    {
        var totalPages = (total + pageSize - 1) / pageSize;
        var start = ((page - 1) * pageSize) + 1;
        var count = Math.Max(0, Math.Min(pageSize, total - ((page - 1) * pageSize)));
        var records = Enumerable.Range(start, count).Select(i => Raw(i)).ToArray();
        return Page(page, pageSize, totalPages, total, records);
    }

    /// <summary>
    /// Creates an <see cref="InventoryPage"/> instance using a null logger for test assertions.
    /// </summary>
    /// <param name="page">The page number for the page envelope.</param>
    /// <param name="pageSize">The page size for the page envelope.</param>
    /// <param name="totalPages">The total number of pages reported by the envelope.</param>
    /// <param name="totalRecords">The total number of records reported by the envelope.</param>
    /// <param name="records">The raw records included on the page.</param>
    /// <returns>A new <see cref="InventoryPage"/> instance.</returns>
    public static InventoryPage Page(int page, int pageSize, int totalPages, int totalRecords, params RawInventoryRecord?[] records) =>
        new(page, pageSize, totalPages, totalRecords, records, NullLogger<InventoryPage>.Instance);

    /// <summary>
    /// Serializes a page envelope object and its records into a JSON string.
    /// </summary>
    /// <param name="page">The page number included in the JSON payload.</param>
    /// <param name="pageSize">The page size included in the JSON payload.</param>
    /// <param name="totalPages">The total page count included in the JSON payload.</param>
    /// <param name="totalRecords">The total record count included in the JSON payload.</param>
    /// <param name="records">The record objects serialized into the <c>records</c> array.</param>
    /// <returns>A JSON representation of the page envelope.</returns>
    public static string PageJson(int page, int pageSize, int totalPages, int totalRecords, params object[] records) =>
        JsonSerializer.Serialize(new { records, page, pageSize, totalPages, totalRecords });

    /// <summary>
    /// Creates a <see cref="RawInventoryRecord"/> test fixture with optional overrides.
    /// </summary>
    /// <param name="id">The record identifier.</param>
    /// <param name="category">The category name; defaults to <c>"Electronics"</c>.</param>
    /// <param name="price">The unit price; defaults to <c>10m</c>.</param>
    /// <param name="quantity">The item quantity; defaults to <c>1</c>.</param>
    /// <param name="updated">Optional timestamp override; defaults to <see cref="T0"/>.</param>
    /// <param name="name">Optional item name override; defaults to <c>"Item {id}"</c>.</param>
    /// <returns>A populated <see cref="RawInventoryRecord"/> instance.</returns>
    public static RawInventoryRecord Raw(
        long id,
        string category = "Electronics",
        decimal price = 10m,
        int quantity = 1,
        DateTimeOffset? updated = null,
        string? name = null) =>
        new(id, name ?? $"Item {id}", category, price, quantity, updated ?? T0);

    /// <summary>
    /// Creates a normalized <see cref="InventoryRecord"/> test fixture with optional overrides.
    /// </summary>
    /// <param name="id">The record identifier.</param>
    /// <param name="category">The category name; defaults to <c>"Electronics"</c>.</param>
    /// <param name="price">The unit price; defaults to <c>10m</c>.</param>
    /// <param name="quantity">The item quantity; defaults to <c>1</c>.</param>
    /// <param name="updatedUtc">Optional UTC timestamp override; defaults to <see cref="T0"/> in UTC.</param>
    /// <param name="name">Optional item name override; defaults to <c>"Item {id}"</c>.</param>
    /// <returns>A populated <see cref="InventoryRecord"/> instance.</returns>
    public static InventoryRecord Record(
        long id,
        string category = "Electronics",
        decimal price = 10m,
        int quantity = 1,
        DateTime? updatedUtc = null,
        string? name = null) =>
        new(id, name ?? $"Item {id}", category, price, quantity, updatedUtc ?? T0.UtcDateTime);

    /// <summary>
    /// Creates an anonymous object shaped like an upstream JSON inventory record.
    /// </summary>
    /// <param name="id">The record identifier.</param>
    /// <param name="category">The category name; defaults to <c>"Electronics"</c>.</param>
    /// <param name="price">The unit price; defaults to <c>149.99m</c>.</param>
    /// <param name="quantity">The item quantity; defaults to <c>12</c>.</param>
    /// <param name="updated">The ISO-8601 timestamp string; defaults to <c>"2026-10-15T12:30:00Z"</c>.</param>
    /// <returns>An object suitable for JSON serialization as a raw record.</returns>
    public static object RecordJson(
        long id,
        string category = "Electronics",
        decimal price = 149.99m,
        int quantity = 12,
        string updated = "2026-10-15T12:30:00Z") =>
        new { id, name = $"Item {id}", category, price, quantity, lastUpdated = updated };

    /// <summary>
    /// Creates an array of sequential <see cref="RawInventoryRecord"/> fixtures with identifiers <c>1</c> through <paramref name="count"/>.
    /// </summary>
    /// <param name="count">The number of raw records to generate.</param>
    /// <returns>An array of generated <see cref="RawInventoryRecord"/> instances.</returns>
    public static RawInventoryRecord[] Records(int count) =>
            [.. Enumerable.Range(1, count).Select(i => Raw(i))];
}
