namespace InventoryAggregation.Api.Aggregation;

using InventoryAggregation.Api.Domain;

/// <summary>
/// Validation and conversion helpers for <see cref="RawInventoryRecord"/> instances received from upstream.
/// </summary>
internal static class RawInventoryRecordExtensions
{
    /// <summary>
    /// Validates a <see cref="RawInventoryRecord"/> and converts it into an <see cref="InventoryRecord"/> when all
    /// required fields are present and valid.
    /// </summary>
    /// <param name="raw">The raw record to validate and convert, possibly <see langword="null"/>.</param>
    /// <param name="record">
    /// When this method returns <see langword="true"/>, contains the normalized <see cref="InventoryRecord"/>;
    /// otherwise <see langword="null"/>.
    /// </param>
    /// <param name="problem">
    /// When this method returns <see langword="false"/>, describes why the record was rejected; otherwise an empty
    /// string.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="raw"/> was valid and converted; otherwise <see langword="false"/>.
    /// </returns>
    internal static bool TryToInventoryRecord(
        this RawInventoryRecord? raw,
        out InventoryRecord? record,
        out string problem)
    {
        if (raw is null)
        {
            record = null;
            problem = "the record is null";
            return false;
        }

        if (!TryValidateTextFields(raw, out problem))
        {
            record = null;
            return false;
        }

        if (!TryValidateNumericAndTimestampFields(raw, out problem))
        {
            record = null;
            return false;
        }

        record = new InventoryRecord(
            raw.Id!.Value,
            raw.Name!.Trim(),
            raw.Category!.Trim(),
            raw.Price!.Value,
            raw.Quantity!.Value,
            raw.LastUpdated!.Value.UtcDateTime);
        problem = string.Empty;
        return true;
    }

    /// <summary>
    /// Validates that a non-null <see cref="RawInventoryRecord"/> has a present identifier and non-blank name and
    /// category strings.
    /// </summary>
    /// <param name="raw">The non-null raw record being validated.</param>
    /// <param name="problem">
    /// When this method returns <see langword="false"/>, contains the reason text validation failed; otherwise an empty
    /// string.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if identifier, name, and category checks pass; otherwise <see langword="false"/>.
    /// </returns>
    private static bool TryValidateTextFields(RawInventoryRecord raw, out string problem)
    {
        if (raw.Id is null)
        {
            problem = "id is missing";
            return false;
        }

        if (string.IsNullOrWhiteSpace(raw.Name))
        {
            problem = "name is missing or blank";
            return false;
        }

        if (string.IsNullOrWhiteSpace(raw.Category))
        {
            problem = "category is missing or blank";
            return false;
        }

        problem = string.Empty;
        return true;
    }

    /// <summary>
    /// Validates that a non-null <see cref="RawInventoryRecord"/> has non-negative price and quantity values and a
    /// present <see cref="RawInventoryRecord.LastUpdated"/> timestamp.
    /// </summary>
    /// <param name="raw">The non-null raw record being validated.</param>
    /// <param name="problem">
    /// When this method returns <see langword="false"/>, contains the reason numeric or timestamp validation failed;
    /// otherwise an empty string.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if price, quantity, and timestamp checks pass; otherwise <see langword="false"/>.
    /// </returns>
    private static bool TryValidateNumericAndTimestampFields(RawInventoryRecord raw, out string problem)
    {
        if (raw.Price is null)
        {
            problem = "price is missing";
            return false;
        }

        if (raw.Price < 0m)
        {
            problem = "price is negative";
            return false;
        }

        if (raw.Quantity is null)
        {
            problem = "quantity is missing";
            return false;
        }

        if (raw.Quantity < 0)
        {
            problem = "quantity is negative";
            return false;
        }

        if (raw.LastUpdated is null)
        {
            problem = "lastUpdated is missing";
            return false;
        }

        problem = string.Empty;
        return true;
    }
}