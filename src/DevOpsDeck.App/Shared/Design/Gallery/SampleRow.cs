namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>An invented list row for the gallery: no real organisation, project or person.</summary>
public sealed record SampleRow(
    StatusKind Status,
    string Title,
    string Identifier,
    string Metadata,
    IReadOnlyList<SampleBadge> Badges);

public sealed record SampleBadge(string Text, BadgeTone Tone);

/// <summary>An invented work item state for the gallery: its colour as Azure DevOps would send it, or none.</summary>
public sealed record SampleState(string Name, HexColour? Colour, StatusKind Status);

/// <summary>A work item type's icon in the gallery: its icon key and its colour from data (null: neutral).</summary>
public sealed record SampleTypeIcon(string Name, string IconKey, HexColour? Colour);

/// <summary>A foreground token shown on a background token, with its computed contrast.</summary>
public sealed record TokenPair(string Foreground, string Background);
