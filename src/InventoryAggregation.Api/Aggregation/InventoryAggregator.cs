using InventoryAggregation.Api.Domain;

namespace InventoryAggregation.Api.Aggregation;

/// <summary>
/// The required aggregation: drop zero-quantity records, group by category, then total value, count, most recently
/// updated record and the contributing items per category. Knows nothing about HTTP; deterministic output ordering.
/// </summary>
/// <remarks>
/// Single pass: every record is visited once and folded into a per-category accumulator, instead of the earlier
/// filter / group / order / sum / order pipeline that walked the data several times. Behaviour is identical (see the tests);
/// the benchmarks in the test project compare the cost.
/// </remarks>
public sealed class InventoryAggregator : IInventoryAggregator
{
    /// <summary>Groups available records by category and calculates each category's totals and latest record.</summary>
    /// <param name="records">The validated inventory records to aggregate.</param>
    /// <param name="query">Optional filtering and sorting parameters.</param>
    /// <returns>The category aggregates and the number of zero-quantity records excluded.</returns>
    public AggregationResult Aggregate(IEnumerable<InventoryRecord> records, ReportQuery? query = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ReportQuery effectiveQuery = query ?? new ReportQuery();

        var all = records.ToList();
        var eligible = FilterRecords(all, effectiveQuery, out var zeroExcludedCount);
        var accumulators = BuildAccumulators(eligible);
        var filteredCategories = BuildAndFilterCategories(accumulators, effectiveQuery.MinValue);
        var sortedCategories = SortCategories(filteredCategories, effectiveQuery.SortBy ?? QuerySortField.Category);

        return new AggregationResult(sortedCategories, zeroExcludedCount);
    }

    private static List<InventoryRecord> FilterRecords(
        List<InventoryRecord> all,
        ReportQuery query,
        out int zeroExcludedCount)
    {
        var eligible = query.IncludeZero
            ? all
            : [.. all.Where(static r => r.Quantity > 0)];

        zeroExcludedCount = query.IncludeZero ? 0 : all.Count - eligible.Count;

        if (string.IsNullOrWhiteSpace(query.Category))
        {
            return eligible;
        }

        var targetCategory = query.Category.Trim();
        return [.. eligible.Where(r => string.Equals(r.Category, targetCategory, StringComparison.OrdinalIgnoreCase))];
    }

    private static Dictionary<string, CategoryAccumulator> BuildAccumulators(IEnumerable<InventoryRecord> eligible)
    {
        // Case-insensitive grouping: "electronics" and "Electronics" are one category.
        var accumulators = new Dictionary<string, CategoryAccumulator>(StringComparer.OrdinalIgnoreCase);

        foreach (var record in eligible)
        {
            if (!accumulators.TryGetValue(record.Category, out var accumulator))
            {
                accumulator = new CategoryAccumulator();
                accumulators.Add(record.Category, accumulator);
            }

            accumulator.Add(record);
        }

        return accumulators;
    }

    private static List<CategoryAggregate> BuildAndFilterCategories(
        Dictionary<string, CategoryAccumulator> accumulators,
        decimal? minValue)
    {
        var built = accumulators.Values.Select(static a => a.Build());

        return minValue is { } threshold
            ? [.. built.Where(c => c.TotalInventoryValue >= threshold)]
            : [.. built];
    }

    private static List<CategoryAggregate> SortCategories(
        IEnumerable<CategoryAggregate> categories,
        QuerySortField sortBy)
    {
        var list = categories.ToList();
        list.Sort((a, b) => CompareCategories(a, b, sortBy));
        return list;
    }

    private static int CompareCategories(
        CategoryAggregate a,
        CategoryAggregate b,
        QuerySortField sortBy)
    {
        var comparison = sortBy switch
        {
            QuerySortField.Value => b.TotalInventoryValue.CompareTo(a.TotalInventoryValue),
            QuerySortField.Count => b.AvailableRecordCount.CompareTo(a.AvailableRecordCount),
            QuerySortField.Updated => b.MostRecentlyUpdated.LastUpdatedUtc.CompareTo(a.MostRecentlyUpdated.LastUpdatedUtc),
            _ => 0,
        };

        return comparison != 0
            ? comparison
            : string.Compare(a.Category, b.Category, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Running totals for one category while the input is streamed once.</summary>
    private sealed class CategoryAccumulator
    {
        private readonly List<InventoryRecord> _items = [];
        private InventoryRecord? _mostRecent;
        private decimal _total;

        /// <summary>Folds one available record into the category's figures.</summary>
        /// <param name="record">The record to add; its quantity is already known to be positive.</param>
        public void Add(InventoryRecord record)
        {
            _items.Add(record);
            _total += record.Price * record.Quantity;

            // Newest wins; on equal timestamps the lowest id wins so the result is deterministic.
            if (_mostRecent is null
                || record.LastUpdatedUtc > _mostRecent.LastUpdatedUtc
                || (record.LastUpdatedUtc == _mostRecent.LastUpdatedUtc && record.Id < _mostRecent.Id))
            {
                _mostRecent = record;
            }
        }

        /// <summary>Produces the finished aggregate. Call only after at least one record was added.</summary>
        /// <returns>The category's figures and its items ordered by id.</returns>
        public CategoryAggregate Build()
        {
            _items.Sort(static (a, b) => a.Id.CompareTo(b.Id));

            // The display name is the spelling used by the lowest-id record in the group.
            return new CategoryAggregate(
                _items[0].Category,
                Math.Round(_total, 2, MidpointRounding.AwayFromZero),
                _items.Count,
                _mostRecent!,
                _items);
        }
    }
}
