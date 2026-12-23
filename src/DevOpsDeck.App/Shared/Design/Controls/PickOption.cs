namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// One choice in a <see cref="ComboField"/>'s list: the value a pick writes into the field, what the list shows, and a
/// quieter second part. A plain record, so view models build and filter lists without Avalonia types.
/// </summary>
/// <param name="Value">What a pick puts in the field (a pipeline's id, a field's reference name).</param>
/// <param name="Label">What the list shows (a pipeline's name); the value when they are the same.</param>
/// <param name="Detail">A second, quieter part (<c>#51</c>, a field's friendly name), or null.</param>
/// <param name="Scope">What the owner filters by beside the text (a stage's pipeline id), or null.</param>
public sealed record PickOption(string Value, string Label, string? Detail = null, string? Scope = null)
{
    /// <summary>A quiet part at the row's right end (when a branch last changed), or null.</summary>
    public string? EndDetail { get; init; }

    /// <summary>A heading between groups of options: shown, never picked (the arrows and a click pass it by).</summary>
    public bool IsHeading { get; private init; }

    public bool IsOption => !IsHeading;

    /// <summary>The heading <paramref name="text"/>.</summary>
    public static PickOption Heading(string text) => new(string.Empty, text) { IsHeading = true };

    /// <summary>The label and the detail, as one line.</summary>
    public string Text => Detail is { Length: > 0 } detail ? $"{Label}  {detail}" : Label;

    public override string ToString() => Label;
}
