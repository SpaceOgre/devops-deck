using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.MyWork;

/// <summary>
/// What several projects ask of Azure DevOps, each as busy as the default fixtures' one: the counts of
/// docs/agents/projects.md, "The load of several projects". A quarter of an hour of four busy projects is some two thousand
/// answers read, so the cases take a few seconds each.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ProjectLoadTests
{
    /// <summary>The most a minute with My work shown, whichever projects there are.</summary>
    private const int MostPerMinute = 140;

    [Test]
    public async Task One_project_costs_the_same_whether_there_could_be_several_or_not()
    {
        using var one = new ManyProjects([], notifications: true);

        await Assert.That(await PerMinuteAsync(one, shown: true, window: true)).IsBetween(65, 67);
        await Assert.That(await PerMinuteAsync(one, shown: false, window: true)).IsBetween(9, 11);
        await Assert.That(await PerMinuteAsync(one, shown: false, window: false)).IsBetween(2, 3);
    }

    [Test]
    [Arguments("EEE")]
    [Arguments("EEN")]
    [Arguments("ENN")]
    public async Task Four_projects_stay_within_the_organisations_budget(string others)
    {
        using var many = new ManyProjects(Follow(others), notifications: true);

        await Assert.That(await PerMinuteAsync(many, shown: true, window: true)).IsLessThanOrEqualTo(MostPerMinute);
        // Each is read still: a list that never got its turn would cost nothing.
        var shown = many.Sent.Where(s => s.At > many.Test.Time.GetUtcNow().AddMinutes(-10)).ToLookup(s => s.Project);
        foreach (var project in new[] { 2, 3, 4 })
        {
            await Assert.That(shown[project].Count()).IsGreaterThan(100);
        }

        await Assert.That(await PerMinuteAsync(many, shown: false, window: false)).IsLessThanOrEqualTo(10);
        // 30 to 34 are measured, by how the answers fall: the first project's lists all at once (20), and two of the others'
        // with six detail reads each and the few that a list asks for beside them.
        await Assert.That(many.MostAtOnce).IsLessThanOrEqualTo(20 + (ProjectPace.ListsAtOnce * (RequestGate.PerRefresh + 3)));
    }

    [Test]
    public async Task A_hidden_window_without_notifications_asks_for_nothing_of_any_project()
    {
        using var many = new ManyProjects(Follow("EN"), notifications: false);
        many.Show(true);
        await many.SettleAsync();

        await Assert.That(await PerMinuteAsync(many, shown: false, window: false)).IsEqualTo(0);
    }

    private static List<ProjectFollow> Follow(string others) =>
        [.. others.Select(c => c == 'E' ? ProjectFollow.Everything : ProjectFollow.WhatNeedsMe)];

    // Over ten minutes, which every interval shown and while hidden is a part of, after a round of all of them.
    private static async Task<double> PerMinuteAsync(ManyProjects many, bool shown, bool window)
    {
        many.Show(shown);
        many.Test.Sync.Visibility.IsWindowVisible = window;
        await many.SettleAsync();
        await many.PassAsync(SyncSchedule.HiddenInterval);
        var before = many.Sent.Count;
        await many.PassAsync(TimeSpan.FromMinutes(10));
        return (many.Sent.Count - before) / 10.0;
    }
}
