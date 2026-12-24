namespace DevOpsDeck.App.Shared.Connection;

/// <summary>What the two ways to follow a project mean, in the words of Settings and the "Add a project" dialog.</summary>
public static class FollowText
{
    public const string Everything = "Everything";

    public const string WhatNeedsMe = "What needs me";

    public static string Of(ProjectFollow follow) => follow == ProjectFollow.WhatNeedsMe
        ? "Your reviews, your pull requests, your failed runs and approvals. It costs few requests."
        : "Your work items too, with the project's own team.";
}
