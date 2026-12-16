using InventoryAggregation.Api.Domain;

namespace InventoryAggregation.Api.Aggregation;

internal static class RawInventoryRecordExtensions
{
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