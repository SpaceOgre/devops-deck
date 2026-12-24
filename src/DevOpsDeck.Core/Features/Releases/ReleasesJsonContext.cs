using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Features.Releases;

// Enums as names, as in every cache context, so a renumbered enum never misreads a cached snapshot.
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(ReleaseData))]
internal sealed partial class ReleasesJsonContext : JsonSerializerContext;
