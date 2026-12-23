using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// What F5 reads and shows, checked on the app's own shell: the window tests press the key, the others call what the key
/// calls (<see cref="MainWindowViewModel.RefreshKey"/>).
/// </summary>
/// <param name="fixtures">The fixtures the shell reads.</param>
/// <param name="test">The services over them.</param>
/// <param name="shell">The shell, started.</param>
/// <param name="settle">Lets what is queued run between two looks (a window also lays out).</param>
internal sealed class RefreshCheck(DefaultFixtures fixtures, TestServices test, MainWindowViewModel shell, Func<Task> settle)
{
    private const string Edited = " (edited since)";
    private static readonly TimeSpan _guard = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Runs <paramref name="press"/> on what the shell shows once Azure DevOps answers differently: the page's lists, the tab
    /// beside and the panes' on-demand reads are read again, each request once however many want it, and the second
    /// answer is shown.
    /// </summary>
    /// <param name="press">Presses F5, or calls what it calls.</param>
    /// <param name="paneReads">The page's pane must read something again.</param>
    /// <param name="showsText">The page's pane must show a text it read, so that the second answer can be looked for.</param>
    /// <param name="job">A job must be open, and its log read again.</param>
    /// <param name="found">What is wrong is added here.</param>
    public async Task CheckRefreshAsync(Action press, bool paneReads, bool showsText, bool job, List<string> found)
    {
        // What the page's own refresh reads, and what the tab's own F5 read reads (by id, or its list's refresh).
        var pageReads = await ReadsOf("the page's refresh", () => (shell.CurrentPage as IRefreshable)?.Refresh());
        var tab = shell.ShowsSidePane ? shell.SidePane.ActiveTab : null;
        var tabReads = tab is null ? [] : await ReadsOf("the tab's reload", tab.Reload);
        // And what the panes' own refresh reads (an open job's timeline and shown step's log; a pull request's or a
        // work item's on-demand reads; a version's contents): the selection's on the page and the tab beside's.
        var subject = (shell.CurrentPage as IPanePage)?.SubjectContent;
        var panes = new[] { subject, tab?.Content }.OfType<IPaneRefresh>().ToList();
        var reread = panes.Count == 0 ? [] : await ReadsOf("the panes' refresh", () =>
        {
            var since = SelectionLoad.Mark();
            panes.ForEach(p => p.RefreshInPane(since));
        });
        if (job && !reread.Any(r => r.Contains("/logs/", StringComparison.Ordinal)))
        {
            found.Add("the case has no open job, or its refresh read nothing");
        }

        if (paneReads && reread.Count == 0)
        {
            found.Add($"the pane's refresh read nothing (subject {subject?.GetType().Name})");
        }

        // Azure DevOps answers differently from now on: the tab's title has changed.
        // And a text the page's pane shows, read on demand, has changed.
        var title = tab?.Title;
        var remote = tab is not null && tab.Ref.Kind != "help" && !string.IsNullOrEmpty(title);
        var sample = Sample(PaneText(subject));
        if (showsText && sample is null)
        {
            found.Add($"the pane shows no text to change: {PaneText(subject)} ({subject?.GetType().Name})");
        }

        fixtures.Capture.MapBody = (_, text) =>
        {
            text = remote ? text.Replace(title!, title + Edited, StringComparison.Ordinal) : text;
            return sample is null ? text : text.Replace(sample, sample + Edited, StringComparison.Ordinal);
        };

        // One second on the clock (far below any polling interval), so a new read of the tab shows in LoadedAt.
        test.Time.Advance(TimeSpan.FromSeconds(1));
        var tabLoadedAt = tab?.LoadedAt;
        var reads = await ReadsOf("F5", press);

        foreach (var missing in pageReads.Distinct().Where(r => !reads.Contains(r)))
        {
            found.Add($"F5 did not refresh the page (no {missing})");
        }

        // Each request at most as often as the page's refresh and the tab's own read make it together; a request
        // both make (the tab's item in the page's list) is made once. One exception, the same as for the page's own
        // selected row: a listed pull request that changed has its conversation read by its pane (the list's read
        // of its threads only counts comments), once.
        var conversation = tab?.Ref.Kind == PullRequestsFeature.ItemKind ? $"/pullRequests/{tab.Ref.Id}/threads?" : null;
        foreach (var group in reads.GroupBy(r => r))
        {
            // An open job's reads come on top, once each where neither the page nor the tab reads them; its run's
            // timeline, which a page's list of running runs reads too, once more (the job asks for it itself).
            var asked = reread.Count(r => r == group.Key);
            var allowed = pageReads.Count(r => r == group.Key) + (pageReads.Contains(group.Key) ? 0 : tabReads.Count(r => r == group.Key))
                + (tabReads.Contains(group.Key) ? 0 : !pageReads.Contains(group.Key) ? asked : group.Key.Contains("/timeline", StringComparison.Ordinal) ? asked : 0)
                + (remote && conversation is not null && pageReads.Contains(group.Key) && group.Key.Contains(conversation, StringComparison.Ordinal) ? 1 : 0);
            if (group.Count() > allowed)
            {
                found.Add($"F5 read {group.Key} {group.Count()} times, at most {allowed} expected (the page's refresh read [{string.Join(", ", pageReads)}]; the tab's reload [{string.Join(", ", tabReads)}])");
            }
        }

        foreach (var missing in reread.Distinct().Where(r => !reads.Contains(r)))
        {
            found.Add($"F5 did not refresh the pane (no {missing})");
        }

        if (sample is not null && PaneText(subject)?.Contains(sample + Edited, StringComparison.Ordinal) != true)
        {
            found.Add($"after F5 the pane does not show the new answer's '{sample}{Edited}'");
        }

        foreach (var missing in tabReads.Distinct().Where(r => !reads.Contains(r)))
        {
            found.Add($"F5 did not read the tab's item again (no {missing})");
        }

        if (tab is not null && !(tab.LoadedAt > tabLoadedAt))
        {
            found.Add($"F5 started no new read of the tab {tab.Name} (read at {tabLoadedAt:O}, now {tab.LoadedAt:O})");
        }

        if (remote && tab!.Title?.EndsWith(Edited, StringComparison.Ordinal) != true)
        {
            found.Add($"after F5 the tab shows '{tab.Title}', not the new answer's '{title}{Edited}': it showed the row read before");
        }
    }

    /// <summary>
    /// The requests one step makes, once everything it started has settled: a GET by its address, a request with a body
    /// (a work item batch) by its address and body, so two batches of different items count as two requests.
    /// </summary>
    public async Task<List<string>> ReadsOf(string what, Action step)
    {
        await WaitAsync($"before {what}");
        var (requests, bodies) = (fixtures.Requests.Count, fixtures.Capture.Bodies.Count);
        step();
        await WaitAsync(what);
        return
        [
            .. fixtures.Requests.Skip(requests).Where(r => r.StartsWith("GET ", StringComparison.Ordinal)),
            .. fixtures.Capture.Bodies.Skip(bodies).Select(b => $"{b.Method} {b.Uri} {b.Body}"),
        ];
    }

    /// <summary>
    /// Waits until every sync source waits with nothing asked of it, the shell and the side tab are idle and what was queued
    /// has run, and no request came in meanwhile. No clock: the fake one is never advanced to get there. Fails, naming the
    /// step, when that has not happened after a number of rounds (each bounded in real time only as a guard).
    /// </summary>
    public async Task WaitAsync(string step)
    {
        for (var round = 0; round < 12; round++)
        {
            var before = fixtures.Requests.Count;
            await Guarded(test.Sync.WhenSettledAsync(), step, "the sync sources");
            await Guarded(shell.WhenIdleAsync(), step, "the shell");
            if (shell.SidePane.ActiveTab is IItemTab tab)
            {
                await Guarded(tab.WhenIdleAsync(), step, "the side tab");
            }

            await settle();
            await Guarded(test.Sync.WhenSettledAsync(), step, "the sync sources");
            if (fixtures.Requests.Count == before)
            {
                return;
            }
        }

        throw new InvalidOperationException($"Still reading after {step}: {fixtures.Requests.Count} requests and counting.");
    }

    private static async Task Guarded(Task task, string step, string what)
    {
        try
        {
            await task.WaitAsync(_guard);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"After {step}, {what} did not settle within {_guard.TotalSeconds:0} s.");
        }
    }

    // The text a pane shows that it read on demand: a pull request's description (read by id when the list's is cut), a
    // work item's description, a version's work items.
    private static string? PaneText(object? pane) => pane switch
    {
        PullRequestDetailViewModel pr => pr.Selected?.Description,
        // A work item's HTML text becomes Markdown with its punctuation escaped ("\(edited since\)"): compared without the escapes.
        WorkItemDetailViewModel wi => wi.Selected?.PaneData?.Details?.Description.Markdown.Replace("\\", string.Empty, StringComparison.Ordinal),
        ReleaseDetailViewModel release => release.Contents is { } contents
            ? string.Join(" | ", contents.Groups.Select(g => g.Head.Snapshot.Title))
            : null,
        _ => null,
    };

    // A few plain words of the text (letters and spaces, as they stand in the JSON answer), to change in the next answer.
    private static string? Sample(string? text)
    {
        var match = text is null ? null : Regex.Match(text, "[A-Za-z][A-Za-z ]{15,}[A-Za-z]");
        return match is { Success: true } ? match.Value[..Math.Min(match.Value.Length, 30)].TrimEnd() : null;
    }
}
