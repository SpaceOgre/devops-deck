namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>Where a git graph goes.</summary>
internal enum GitWay
{
    Right,
    Down,
    Up,
}

/// <summary>What a commit looks like. A type that the text gives a merge takes the place of its own look, as in Mermaid.</summary>
internal enum GitMark
{
    Normal,
    Reverse,
    Highlight,
    Merge,
    CherryPick,
}

/// <summary>Why a line goes from one commit to a later one.</summary>
internal enum GitTie
{
    /// <summary>It is the next one on the branch.</summary>
    Lane,

    /// <summary>It is the first one on a branch that starts there.</summary>
    Fork,

    Merge,
    CherryPick,
}

/// <param name="From">The commit it starts at, by its number.</param>
internal readonly record struct GitLink(int From, GitTie Tie);

/// <param name="Lane">The branch it is on, by its place among <see cref="GitGraph.Lanes"/>.</param>
/// <param name="Name">What is written at it: its id, or its message when it has none. Null for nothing.</param>
internal sealed record GitCommit(int Lane, GitMark Mark, string? Name, IReadOnlyList<string> Tags, IReadOnlyList<GitLink> Links);

/// <summary>What a git graph's text says.</summary>
/// <param name="Lanes">The names of the branches in the order they are drawn in.</param>
/// <param name="Commits">In the order of the text: a line always goes to a later one.</param>
internal sealed record GitGraph(GitWay Way, IReadOnlyList<string> Lanes, IReadOnlyList<GitCommit> Commits, bool ShowsLanes);
