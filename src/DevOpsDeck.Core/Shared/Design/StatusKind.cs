namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// The five statuses the app colours: a build, a release stage, a check or a review all map to one of these.
/// </summary>
public enum StatusKind
{
    Neutral,
    Succeeded,
    Failed,
    Running,
    Waiting,
}
