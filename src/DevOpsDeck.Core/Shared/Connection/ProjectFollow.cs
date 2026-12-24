namespace DevOpsDeck.App.Shared.Connection;

/// <summary>How much of a project the app shows. Saved by name.</summary>
public enum ProjectFollow
{
    /// <summary>All of it, as the project connected first.</summary>
    Everything,

    /// <summary>Only what waits for the signed-in person: a library's project, say.</summary>
    WhatNeedsMe,
}
