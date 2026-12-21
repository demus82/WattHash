using System.Text.Json.Serialization;
using WattHash.Core.Gpu;
using WattHash.Core.Pricing;

namespace WattHash.Core.Settings;

/// <summary>The one source-generated JSON context for every file WattHash persists.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PriceCacheFile))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(GpuSnapshotFile))]
internal sealed partial class WattHashJsonContext : JsonSerializerContext;
