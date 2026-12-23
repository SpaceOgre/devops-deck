using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.AzureDevOps.Json;

/// <summary>
/// Reads <see cref="ApprovalPermissions"/> sent as a number (<c>3</c>) or as names separated by commas
/// (<c>"view, update"</c>), case-insensitively. Names it does not know are ignored, so a new permission never breaks a
/// read; null or anything else is <see cref="ApprovalPermissions.None"/>. Writes the number.
/// </summary>
public sealed class ApprovalPermissionsConverter : JsonConverter<ApprovalPermissions>
{
    /// <inheritdoc />
    public override ApprovalPermissions Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return reader.TryGetInt32(out var number) ? (ApprovalPermissions)number : ApprovalPermissions.None;
            case JsonTokenType.String:
                return Parse(reader.GetString());
            case JsonTokenType.Null:
                return ApprovalPermissions.None;
            default:
                reader.Skip();
                return ApprovalPermissions.None;
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ApprovalPermissions value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue((int)value);
    }

    /// <summary>Reads names separated by commas, or a number as text.</summary>
    public static ApprovalPermissions Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ApprovalPermissions.None;
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return (ApprovalPermissions)number;
        }

        var result = ApprovalPermissions.None;
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<ApprovalPermissions>(part, ignoreCase: true, out var flag) && Enum.IsDefined(flag))
            {
                result |= flag;
            }
        }

        return result;
    }
}

/// <summary>Reads an <see cref="int"/> sent as a number or as text (<c>"42"</c>); anything else is null.</summary>
public sealed class LenientInt32Converter : JsonConverter<int?>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return reader.TryGetInt32(out var number) ? number : null;
            case JsonTokenType.String:
                return int.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
            case JsonTokenType.Null:
                return null;
            default:
                reader.Skip();
                return null;
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is { } number)
        {
            writer.WriteNumberValue(number);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
