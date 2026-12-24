using System.Text.RegularExpressions;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.CodeHealth;

/// <summary>
/// The app's source: an item and a write name their project. What is forgotten here goes unseen as long as only one project is
/// shown, as an item without a project is the first one's.
/// </summary>
public partial class ItemProjectSourceTests
{
    // Where an item is made of a kind and an id itself: the help topics (of no project), the feeds of notifications (the service
    // adds the project), the sample for a picture, a pull request of a project not worked with (its key names it), the readers.
    private static readonly string[] _makers =
    [
        "HelpFeature.cs", "HelpTopicViewModel.cs", "ItemRef.cs", "MergeQueuePanel.cs", "NotificationCommands.cs", "PaletteItemResult.cs",
        "PipelineNotifications.cs", "PullRequestNotifications.cs", "WorkItemDetailViewModel.cs", "WorkItemNotifications.cs",
    ];

    // Requests made above the line that hands them over.
    private static readonly string[] _madeBefore = ["PullRequestChecks.cs", "PullRequestComments.cs"];

    [Test]
    public async Task An_item_of_Azure_DevOps_is_made_with_its_project()
    {
        List<string> wrong = [];
        foreach (var (path, text) in Sources())
        {
            var file = Path.GetFileName(path);
            wrong.AddRange(RefOf().Matches(text).Select(m => Call(text, m)).Where(c => !c.Contains("Project", StringComparison.OrdinalIgnoreCase)).Select(c => $"{file}: {c}"));
            if (!_makers.Contains(file))
            {
                wrong.AddRange(NewRef().Matches(text).Where(m => !text[(m.Index + Call(text, m).Length)..].StartsWith(" { Project = ", StringComparison.Ordinal)).Select(m => $"{file}: {Call(text, m)}"));
            }
        }

        await Assert.That(string.Join('\n', wrong)).IsEmpty()
            .Because("an item without a project is the first one's: use ActiveConnection.Item, or the kind's RefOf with ActiveConnection.ItemProject");
    }

    [Test]
    public async Task A_request_that_is_sent_names_its_project()
    {
        List<string> wrong = [];
        var seen = 0;
        foreach (var (path, text) in Sources())
        {
            var file = Path.GetFileName(path);
            var calls = Run().Matches(text).Select(m => Call(text, m)).ToList();
            seen += calls.Count;
            wrong.AddRange(calls.Where(c => !NeedsNone().IsMatch(c) && !Names().IsMatch(c) && !(_madeBefore.Contains(file) && c.EndsWith("RunAsync(request)", StringComparison.Ordinal))).Select(c => $"{file}: {c}"));
            wrong.AddRange(Bound().Matches(text).Select(m => Call(text, m)).Where(c => !c.Contains("onnection", StringComparison.Ordinal)).Select(c => $"{file}: {c}"));
        }

        await Assert.That(seen).IsGreaterThan(40);
        await Assert.That(string.Join('\n', wrong)).IsEmpty()
            .Because("a write names the project it goes to (ActionRequest.On, or the connection of BoundActions), so it is refused once that project is gone");
    }

    private static IEnumerable<(string Path, string Text)> Sources() => AppSources.Folders().SelectMany(f => AppSources.Files(Path.GetRelativePath(AppSources.Root(), f), ".cs"));

    // From the match to its closing bracket.
    private static string Call(string text, Match match)
    {
        var depth = 0;
        for (var i = match.Index + match.Length - 1; i < text.Length; i++)
        {
            depth += text[i] switch { '(' => 1, ')' => -1, _ => 0 };
            if (depth == 0)
            {
                return text[match.Index..(i + 1)];
            }
        }

        return text[match.Index..];
    }

    [GeneratedRegex(@"\b(?:PullRequest|WorkItem|PipelineRun|Approval)ItemTab\.RefOf\(")]
    private static partial Regex RefOf();

    [GeneratedRegex(@"\bnew (?:Shared\.Items\.)?ItemRef\(")]
    private static partial Regex NewRef();

    [GeneratedRegex(@"\b_?[aA]ctions\.RunAsync\(")]
    private static partial Regex Run();

    [GeneratedRegex(@"\bnew BoundActions<[^>]+>\(")]
    private static partial Regex Bound();

    // Copies, choices on this computer and pages opened: nothing is sent to Azure DevOps.
    [GeneratedRegex(@"ActionRequest\.(?:Copy|OpenInBrowser|ForLocalChoice|ForQuestion)\(|\bOpen\w+\.(?:Create|OpenRun)\(|\b(?:Disconnect|ClearCache|RemoveNotificationRegistration)\.Create\(")]
    private static partial Regex NeedsNone();

    [GeneratedRegex(@"\.On\(|\bConnection = ")]
    private static partial Regex Names();
}
