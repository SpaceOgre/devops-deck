using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// How often the lists of a project are read while a page shows them beside another project's (<see cref="ISyncSource.IsBeside"/>),
/// and whose turn it is: so that several projects cost about what two do, and never all ask at one moment. A project shown
/// for itself is read as if it were the only one.
/// </summary>
public sealed class ProjectPace(ActiveConnection connection)
{
    /// <summary>
    /// How often a project is read of which only what needs me is shown, and the longest that one followed whole waits
    /// because of the others.
    /// </summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(2);

    /// <summary>How many lists of the projects beside are read at once, in the whole organisation.</summary>
    public const int ListsAtOnce = 2;

    /// <summary>Whether it is the project connected first, whose lists wait for no turn unless they are shown beside another's.</summary>
    public bool IsFirst => connection.IsFirst;

    /// <summary>What a list waits for before it is read; shared by the organisation's projects.</summary>
    internal SemaphoreSlim Turns => connection.Session.Turns;

    /// <summary>
    /// How often a list is read beside another project's that is read every <paramref name="shown"/> when shown for itself:
    /// the more projects are followed whole, the less often each of those beside, so that together they cost about the same.
    /// </summary>
    public TimeSpan Interval(TimeSpan shown)
    {
        var wanted = connection.Follow == ProjectFollow.WhatNeedsMe
            ? Longest
            : shown * Math.Max(2, connection.Session.Projects.Count(p => p.Follow == ProjectFollow.Everything));
        return wanted > Longest ? (shown > Longest ? shown : Longest) : wanted < shown ? shown : wanted;
    }
}
