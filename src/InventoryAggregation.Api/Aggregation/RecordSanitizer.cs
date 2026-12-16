using InventoryAggregation.Api.Domain;

namespace InventoryAggregation.Api.Aggregation;

/// <summary>
/// Turns raw upstream records into validated ones. A record that cannot be trusted (missing or negative values) is
/// excluded and explained rather than being guessed at or allowed to corrupt a total. Pure and HTTP-free.
/// </summary>
public static class RecordSanitizer
{
    /// <summary>Validates raw records, retaining usable records and reporting excluded ones.</summary>
    /// <param name="raw">The records returned by the upstream API.</param>
    /// <returns>The validated records and descriptions of records that were excluded.</returns>
    public static SanitizationResult Sanitize(IEnumerable<RawInventoryRecord?> raw)
    {
        ArgumentNullException.ThrowIfNull(raw);

        var records = new List<InventoryRecord>();
        var problems = new List<string>();
        var position = 0;

        foreach (var candidate in raw)
        {
            var record = candidate.TryConvert(out var problem);
            if (record is null)
            {
                var label = candidate?.Id is { } id ? $"id {id}" : "unknown id";
                problems.Add($"Record at position {position} ({label}) excluded: {problem}.");
            }
            else
            {
                records.Add(record);
            }

            position++;
        }

        return new SanitizationResult(records, problems);
    }

    /// <summary>Converts one raw record, or explains why it cannot be trusted.</summary>
    /// <param name="raw">The raw record, possibly <see langword="null"/>.</param>
    /// <param name="problem">The reason the record was rejected, or an empty string when it is valid.</param>
    /// <returns>The validated record, or <see langword="null"/> when the record is rejected.</returns>
    private static InventoryRecord? TryConvert(this RawInventoryRecord? raw, out string problem)
        => raw.TryToInventoryRecord(out var record, out problem) ? record : null;
}
