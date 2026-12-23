using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>Source-generated JSON for profiles: camelCase, comments and trailing commas allowed, unknown properties ignored.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(Profile))]
internal sealed partial class ProfileJsonContext : JsonSerializerContext;
