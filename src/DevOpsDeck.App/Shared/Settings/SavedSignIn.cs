using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// How a saved connection signs in when it is not with an access token. It holds no secret: the Azure CLI keeps its own
/// sign-in, and the token it gives is only ever in memory.
/// </summary>
/// <param name="Kind">The way.</param>
/// <param name="Tenant">The organisation's Microsoft Entra tenant, as the organisation said when it was connected; null: it did not.</param>
public sealed record SavedSignIn(AdoSignIn Kind, Guid? Tenant = null);

/// <summary>Reads a way to sign in that this version does not know as none, which asks to connect again: the file is not lost for it.</summary>
internal sealed class SavedSignInConverter : JsonConverter<SavedSignIn>
{
    public override SavedSignIn? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var json = JsonDocument.ParseValue(ref reader);
        try
        {
            return json.RootElement.Deserialize(SettingsJsonContext.Default.SavedSignIn) is { } read && Enum.IsDefined(read.Kind) ? read : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, SavedSignIn value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, SettingsJsonContext.Default.SavedSignIn);
}
