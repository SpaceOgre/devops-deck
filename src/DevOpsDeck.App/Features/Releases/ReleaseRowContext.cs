namespace DevOpsDeck.App.Features.Releases;

/// <summary>What a row shows beside what its entry says.</summary>
/// <param name="Edge">Its edge's colour (<see cref="ReleaseRowMarks.Edge"/>).</param>
/// <param name="Metadata">The line after its name.</param>
/// <param name="Headers">The environments, for the tone of "now".</param>
public sealed record ReleaseRowContext(
    CalendarPhase? Edge, string Metadata, IReadOnlyList<EnvironmentHeader> Headers);
