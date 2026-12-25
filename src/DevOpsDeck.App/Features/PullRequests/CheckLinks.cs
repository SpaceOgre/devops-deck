using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Where a check links: a pipeline run opened beside (<paramref name="Run"/>), with its address for the browser, or a page
/// opened only in the browser (<paramref name="Run"/> null). The value of a check's link on the Overview's cursor.
/// </summary>
/// <param name="Row">The check.</param>
/// <param name="Run">The run to open beside, or null for a page.</param>
/// <param name="Browser">The run's or page's address, for Shift+Enter, Ctrl+click and a page's Enter.</param>
/// <param name="ToolTip">What opening it does: <c>Opens run 9117 beside (Shift+Enter: in the browser)</c>.</param>
public sealed record CheckLink(CheckRow Row, ItemRef? Run, Uri Browser, string ToolTip)
{
    /// <summary>
    /// Which of the checks with this name it is (0 for the first): two build policies without a display name are both
    /// "Build", so the cursor is kept on a check by its name, run and address, else by its name and this place.
    /// </summary>
    public int Nth { get; init; }

    /// <summary>The link to a run newer than the check's own, under the check.</summary>
    public bool IsNewer { get; init; }

    /// <summary>The same check after a refresh: the same name, run and address.</summary>
    public bool IsSameAs(CheckLink other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(Row.Name, other.Row.Name, StringComparison.Ordinal) && Run == other.Run && Browser == other.Browser;
    }
}

/// <summary>A check as the Overview lists it: the row, and its link on the cursor (null for a check that links nowhere).</summary>
/// <param name="Row">The check.</param>
/// <param name="Link">Its link on <see cref="PullRequestDetailViewModel.OverviewCursor"/>, or null.</param>
public sealed record CheckEntry(CheckRow Row, CursorItem? Link)
{
    /// <summary>Whether the row is a link (else plain text).</summary>
    public bool IsLink => Link is not null;

    /// <summary>A newer run of the check's pipeline, under the row: <c>Ran again 14:25: passed</c>; null when none.</summary>
    public string? NewerText { get; init; }

    public CursorItem? NewerLink { get; init; }

    public bool HasNewer => NewerText is not null;

    /// <summary>A passed check's age when its run finished over a day ago: <c>4 days ago</c>.</summary>
    public string? AgeText { get; init; }

    /// <summary>The row's tooltip: what opening it does, or why a build policy has no run; null for a policy that never has one.</summary>
    public string? ToolTip => Row.IsStatus
        ? string.Join("\n", new[] { (Link?.Value as CheckLink)?.ToolTip, RequeueCheck.StatusReason }.OfType<string>())
        : (Link?.Value as CheckLink)?.ToolTip ?? Row.NoRunReason;

    /// <summary>
    /// Why a failed build check's run failed, under the row: <c>E2E tests / Run tests: 2 tests failed</c>; null when not
    /// read (yet) or no job failed.
    /// </summary>
    public string? FailureText { get; init; }

    /// <summary>Whether the line under the row shows.</summary>
    public bool HasFailureText => FailureText is not null;

    /// <summary>A finished build check's tests and coverage, under the row: <c>1,204 passed · 3 failed · 82.4 % lines</c>; null when not read (yet) or none published.</summary>
    public string? TestsSummary { get; init; }

    /// <summary>Whether the tests line shows.</summary>
    public bool HasTestsSummary => TestsSummary is not null;

    /// <summary>A failed check's first failed tests' names, under its failure reason: <c>A, B, C and 2 more</c>; null when none.</summary>
    public string? FailedTestNames { get; init; }

    /// <summary>Whether the failed tests' line shows.</summary>
    public bool HasFailedTestNames => FailedTestNames is not null;

    /// <summary>
    /// Re-queue on this check (<see cref="RequeueCheck.Check"/>): offered when it can run; its tooltip says why not on a
    /// build check that cannot (running, passed), and a status check says it has nothing to re-queue.
    /// </summary>
    public ActionAvailability Requeue { get; init; } = ActionAvailability.Unavailable(string.Empty);

    /// <summary>Whether the row offers its Re-queue button (on the cursor or under the pointer).</summary>
    public bool CanRequeue => Requeue.CanRun;

    /// <summary>Whether this PR's auto-complete is still waiting for this optional policy.</summary>
    public bool CanMakeOptional { get; init; }

    public string MakeOptionalLabel => $"Make {Row.Name} optional on this pull request";

    public string Metadata => CanMakeOptional
        ? $"{(Row.Status switch
        {
            StatusKind.Failed => "Failed",
            StatusKind.Running => "Running",
            StatusKind.Neutral or StatusKind.Succeeded or StatusKind.Waiting => "Waiting",
        })} · Auto-complete is waiting"
        : AgeText is null ? Row.Metadata : WithAge(Row.Metadata, AgeText);

    // passed · required → passed 4 days ago · required
    private static string WithAge(string metadata, string age)
    {
        var at = metadata.IndexOf(" · ", StringComparison.Ordinal);
        return at < 0 ? $"{metadata} {age}" : $"{metadata[..at]} {age}{metadata[at..]}";
    }

    /// <summary>The 1-based place among the checks: what <c>requeue-check:&lt;n&gt;</c> and the palette's command name.</summary>
    public int Place { get; init; }

    /// <summary>The Re-queue button's tooltip.</summary>
    public string RequeueToolTip => $"Queue {Row.Name} again: Azure DevOps runs it again on the current merge commit (Q on the cursor)";
}

/// <summary>
/// A check's link, decided from what the checks already carry (no request): a build policy's run id opens that run
/// beside; a status's target URL is parsed with the one link parser (<see cref="ItemAddresses"/>): a run of the connected
/// project, or of another one the app works with, opens beside, any other page of the organisation in the browser, and an address on another host only in the
/// browser, by the rule Markdown links follow (<see cref="MarkdownLinks.IsWeb"/>: an absolute http(s) address, opened only
/// on a click, never read). Nothing here sends the token anywhere new.
/// </summary>
public static class CheckLinks
{
    /// <summary>
    /// The run tab's action that opens its first failed job, and nothing when no job failed (the pipeline run's
    /// <c>open-failed-job</c>; <c>open-job</c> would fall back to a running or the first job, a green log).
    /// </summary>
    public const string OpenFailedJob = PipelineRunDetailViewModel.OpenFailedJobAction;

    /// <summary>The run tab's action that shows its Tests tab (a check whose tests failed opens there).</summary>
    public const string ShowTests = PipelineRunDetailViewModel.ShowTestsAction;

    /// <summary>The check's link, or null for a check that links nowhere (a policy without a run, an address that is not a web page).</summary>
    public static CheckLink? Of(CheckRow row, ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(connection);
        if (row.RunId is { } runId)
        {
            return RunLink(row, runId, PipelineRunAddress.Url(connection, runId), connection);
        }

        if (ItemAddresses.Parse(connection, row.TargetUrl) is not var (address, of))
        {
            return null;
        }

        if (address is { IsOpenableItem: true, Kind: ItemAddressKind.PipelineRun, Number: { } id })
        {
            return RunLink(row, id, address.Uri, of);
        }

        if (address.Scope != ItemAddressScope.OtherOrganisation)
        {
            return new CheckLink(row, null, address.Uri, "Opens its page in the browser");
        }

        return MarkdownLinks.IsWeb(address.Uri)
            ? new CheckLink(row, null, address.Uri, $"Opens {address.Uri.Authority} in the browser")
            : null;
    }

    private static CheckLink RunLink(CheckRow row, int runId, Uri browser, ActiveConnection of)
    {
        var id = runId.ToString(CultureInfo.InvariantCulture);
        var what = row.IsFailed ? $"Opens run {id} beside, at its failed job when a job failed" : $"Opens run {id} beside";
        var older = row.RunIsNotCurrent ? ": an older run, on older source than the pull request has now" : string.Empty;
        return new CheckLink(row, of.Item(PipelinesFeature.RunItemKind, id), browser, $"{what}{older} (Shift+Enter: in the browser)");
    }
}
