using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InventoryAggregation.Api.Inventory;

/// <summary>
/// Source-generated JSON metadata for the upstream wire format. Compared with reflection-based serialization it removes the
/// start-up cost of building type metadata at run time and the per-call reflection, and it is trim/AOT friendly. The options
/// are the same as before: web defaults (camelCase, case-insensitive property names).
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(InventoryPageDto))]
[ExcludeFromCodeCoverage]
internal sealed partial class InventoryJsonContext : JsonSerializerContext
{
}
