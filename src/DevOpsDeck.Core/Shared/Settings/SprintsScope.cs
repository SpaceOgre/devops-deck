namespace DevOpsDeck.App.Shared.Settings;

/// <summary>Whose work items the Sprints page lists before its filters apply.</summary>
public enum SprintsScope
{
    /// <summary>The whole team's (the default).</summary>
    Everyone,

    /// <summary>Only mine, with the stories they belong to as their headers.</summary>
    Mine,
}
