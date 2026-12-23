namespace DevOpsDeck.App.Shared.Settings;

/// <summary>The order of a pull request's threads on its Comments tab.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(ThreadOrderJsonConverter))]
public enum ThreadOrder
{
    /// <summary>The thread with the latest activity (its newest comment) first: the default.</summary>
    NewestFirst,

    /// <summary>The thread with the earliest activity first.</summary>
    OldestFirst,
}

/// <summary>
/// What the pull request pane remembers about comments, per user in <c>settings.json</c> as <c>comments</c>, one choice
/// for every pull request. An older file without it reads as <see cref="Default"/>: newest first.
/// </summary>
/// <param name="Order">The order of the Comments tab's threads (within a thread the comments are always oldest first).</param>
public sealed record CommentSettings(ThreadOrder Order = ThreadOrder.NewestFirst)
{
    public static CommentSettings Default { get; } = new();
}

/// <summary>
/// Reads <c>comments.order</c> without failing: a known name in any case (<c>OldestFirst</c>, <c>oldestFirst</c>) or its
/// number; anything else (an unknown name, a number out of range, null, an object) reads as
/// <see cref="ThreadOrder.NewestFirst"/>, the default, so one odd value never discards the rest of <c>settings.json</c> or
/// reaches a binding as a value the drop-down does not have. Writes the name.
/// </summary>
internal sealed class ThreadOrderJsonConverter : System.Text.Json.Serialization.JsonConverter<ThreadOrder>
{
    public override ThreadOrder Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        ThreadOrder? read = reader.TokenType switch
        {
            System.Text.Json.JsonTokenType.String when Enum.TryParse<ThreadOrder>(reader.GetString(), ignoreCase: true, out var named)
                && !int.TryParse(reader.GetString(), out _) => named,
            System.Text.Json.JsonTokenType.Number when reader.TryGetInt32(out var number) => (ThreadOrder)number,
            _ => null,
        };
        reader.Skip();
        return read is { } order && Enum.IsDefined(order) ? order : ThreadOrder.NewestFirst;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, ThreadOrder value, System.Text.Json.JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue((Enum.IsDefined(value) ? value : ThreadOrder.NewestFirst).ToString());
    }
}
