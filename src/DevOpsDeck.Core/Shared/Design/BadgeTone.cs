namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// The colour of a <see cref="Controls.Badge"/>: neutral, one of the statuses, one of the environment colours, or a draft
/// (the one outlined tone).
/// </summary>
public enum BadgeTone
{
    Neutral,
    Succeeded,
    Failed,
    Running,
    Waiting,
    Orange,
    Green,
    Teal,
    Slate,

    /// <summary>
    /// A draft: outlined (transparent background, a 1 px border) in a muted blue-grey, so it reads as "not yet
    /// real" next to the filled badges.
    /// </summary>
    Draft,
}
