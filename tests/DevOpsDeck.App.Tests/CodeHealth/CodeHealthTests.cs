using System.Text.RegularExpressions;
using System.Xml.Linq;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.CodeHealth;

/// <summary>
/// The rules of <c>docs/agents/code-health.md</c> that reading the source can check. Each keeps a list of what did not
/// follow it when it was written. Such a list only shrinks: something new has to follow the rule, and an entry that is no
/// longer true fails until it is taken out.
/// </summary>
public sealed partial class CodeHealthTests
{
    private const int MaxClassLines = 800;

    // Rule 1. The files beside the first that put an enum of the client in words or in another type, with two arms or more.
    private static readonly Dictionary<string, string[]> _enumsInMoreFiles = new()
    {
        ["AdoErrorKind"] = ["ConnectionErrors.cs", "LikeComment.cs", "RequeueCheck.cs", "TokenAccess.cs"],
        ["BuildResult"] = ["NewerRuns.cs", "PipelineRunRules.cs"],
        ["DefinitionQueueStatus"] = ["PipelineSummary.cs", "RunPipelineRules.cs"],
        ["GitStatusState"] = ["MergeQueueStatus.cs", "PullRequestRules.cs"],
        ["PullRequestMergeStrategy"] = ["ConnectionProfileText.cs", "MergeStrategyRules.cs"],
        ["PullRequestStatus"] = ["LoadPipelineRuns.cs", "LoadWorkItemEnvironments.cs", "LoadWorkItemPullRequests.cs", "PullRequestMentions.cs", "PullRequestRules.cs", "ReactivatePullRequest.cs"],
        ["TaskResult"] = ["DeploymentRules.cs", "PipelineRunRules.Stages.cs"],
    };

    // Rule 2. The classes over the limit, all their partial files together, each rounded up to the next 25 lines.
    private static readonly Dictionary<string, int> _largeClasses = new()
    {
        ["PullRequestDetailViewModel"] = 3400,
        ["DiffView"] = 1850,
        ["BacklogBoard"] = 1250,
        ["WorkItemDetailViewModel"] = 1300,
        ["DeploymentsForm"] = 1175,
        ["PipelineRunDetailViewModel"] = 1100,
        ["PlanBoard"] = 1100,
        ["PipelineRunRules"] = 1075,
        ["FileDiffViewModel"] = 1050,
        ["HtmlMarkdown"] = 950,
        ["ActionPipeline"] = 925,
        ["ProfileEditorViewModel"] = 850,
        ["WorkItemEnvironmentsRule"] = 875,
    };

    // Rule 6. Text that is meant to wrap or be cut with an ellipsis, and does neither in a horizontal stack, per view.
    private static readonly Dictionary<string, int> _textInStacks = new()
    {
        ["Controls.axaml"] = 1,
        ["FileDiffView.axaml"] = 2,
        ["PipelineDetailView.axaml"] = 1,
        ["PipelineRunDetailView.axaml"] = 5,
        ["ProfileTabView.axaml"] = 2,
        ["PullRequestDetailView.axaml"] = 9,
    };

    // Rule 7. The lines of a test file that wait by time or look at the clock. Wait.cs is the one place that polls, with a limit
    // that fails the test: every other test calls it.
    private static readonly Dictionary<string, int> _timeInTests = new()
    {
        ["BacklogReorderTests.cs"] = 1,
        ["ConfirmDialogPlainWordsTests.cs"] = 1,
        ["FixtureModeTests.cs"] = 1,
        ["Growth.cs"] = 1,
        ["PathSafetyTests.cs"] = 2,
        ["PhoneAppTests.cs"] = 1,
        ["RequestCountTests.cs"] = 1,
        ["WorkItemPullRequestsTests.cs"] = 2,
        ["Wait.cs"] = 5,
    };

    // Rule 8. A slice (left) uses these slices' public types.
    private static readonly Dictionary<string, string[]> _slices = new()
    {
        ["Deployments"] = ["Pipelines", "Releases"],
        ["GitTags"] = ["Pipelines"],
        ["MergeQueue"] = ["GitTags", "PullRequests", "WorkItems"],
        ["MyWork"] = ["Deployments", "Pipelines", "PullRequests", "WorkItems"],
        ["Pipelines"] = ["Deployments", "GitTags", "MyWork", "PullRequests"],
        ["PullRequests"] = ["GitTags", "MyWork", "Pipelines", "WorkItems"],
        ["Releases"] = ["Deployments", "GitTags", "Pipelines", "Sprints", "WorkItems"],
        ["Search"] = ["Wiki"],
        ["Settings"] = ["Deployments", "Help", "MyWork", "Pipelines", "PullRequests"],
        ["Sprints"] = ["WorkItems"],
        ["WorkItems"] = ["Deployments", "MyWork", "Pipelines", "PullRequests", "Releases", "Sprints"],
        ["Wiki"] = ["WorkItems"],
    };

    // Rule 8. The four files that use the shell's file dialogs and clipboard.
    private static readonly string[] _sharedUsesAbove =
    [
        "src/DevOpsDeck.App/Shared/Checkouts/LinkFolderViewModel.cs",
        "src/DevOpsDeck.App/Shared/Checkouts/LocalCheckouts.cs",
        "src/DevOpsDeck.App/Shared/Claude/ClaudeHandoff.cs",
        "src/DevOpsDeck.App/Shared/Claude/SendToClaudeViewModel.cs",
    ];

    /// <summary>Rule 1.</summary>
    [Test]
    public async Task An_enum_of_the_client_is_translated_in_one_file()
    {
        var sources = AppFiles(".cs").ToList();
        var found = new Dictionary<string, string[]>();
        foreach (var name in typeof(AdoApiException).Assembly.GetExportedTypes().Where(t => t.IsEnum).Select(t => t.Name).Order(StringComparer.Ordinal))
        {
            var arm = new Regex($@"\b{name}\.\w+(?:\s+or\s+[\w.]+)*(?:\s+when\s[^=]*)?\s*=>", RegexOptions.CultureInvariant);
            string[] files = [.. sources.Where(f => arm.Count(f.Text) >= 2).Select(f => Path.GetFileName(f.Path))];
            if (files.Length > 1)
            {
                found[name] = files;
            }
        }

        await Assert.That(Lines(found)).IsEqualTo(Lines(_enumsInMoreFiles))
            .Because("a client enum is put in words or in another type in one file; use that file's function (rule 1 of code-health.md)");
    }

    /// <summary>Rule 2: a class's partial files are added up, so another file does not make it smaller.</summary>
    [Test]
    public async Task A_class_stays_under_the_line_limit_and_todays_larger_ones_only_shrink()
    {
        var sizes = AppFiles(".cs")
            .GroupBy(f => ClassOf(f.Path), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(f => f.Text.Count(c => c == '\n')), StringComparer.Ordinal);
        List<string> wrong = [];
        foreach (var (name, lines) in sizes)
        {
            var allowed = _largeClasses.GetValueOrDefault(name, MaxClassLines);
            if (lines > allowed)
            {
                wrong.Add($"{name}: {lines} lines, at most {allowed}. Put the new area in a class of its own");
            }
            else if (allowed > MaxClassLines && lines <= allowed - 25)
            {
                wrong.Add($"{name}: {lines} lines now. {(lines <= MaxClassLines ? "Take it off the list" : $"Set its number to {(lines + 24) / 25 * 25}")}");
            }
        }

        wrong.AddRange(_largeClasses.Keys.Where(k => !sizes.ContainsKey(k)).Select(k => $"{k} is gone. Take it off the list"));
        FailOn(wrong);
    }

    /// <summary>Rule 4. <c>PullRequestLists</c> holds two sources, read side by side: mine and those I review.</summary>
    [Test]
    public async Task A_list_read_again_and_again_derives_from_the_one_base()
    {
        var own = AppSources.Assemblies.SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ISharedSources).IsAssignableFrom(t) && !DerivesFromConnectionList(t))
            .Select(t => t.Name);
        await Assert.That(own).IsEquivalentTo(["PullRequestLists"]);

        var makers = AppFiles(".cs").Where(f => SourceMade().IsMatch(f.Text)).Select(f => Path.GetFileName(f.Path));
        await Assert.That(makers).IsEquivalentTo(["PullRequestLists.cs", "ConnectionList.cs"]);
    }

    /// <summary>Rule 5: <see cref="AdoApiException.WriteMayHaveArrived"/> is asked, never a range of status numbers.</summary>
    [Test]
    public async Task Whether_a_write_may_have_arrived_is_never_asked_of_a_status_number()
    {
        var asked = AppFiles(".cs").Where(f => CodeLines(f.Text).Any(l => StatusNumber().IsMatch(l))).Select(f => f.Path);

        await Assert.That(string.Join('\n', asked)).IsEmpty().Because("ask AdoApiException.WriteMayHaveArrived (rule 5 of code-health.md)");
    }

    /// <summary>Rule 6: a horizontal stack gives its text all the width it asks for, so it neither wraps nor gets an ellipsis.</summary>
    [Test]
    public async Task Text_that_may_be_long_is_not_in_a_horizontal_stack()
    {
        var found = AppFiles(".axaml")
            .Select(f => (f.Path, Count: XDocument.Parse(f.Text).Descendants().Count(IsLongTextInStack)))
            .Where(f => f.Count > 0)
            .ToDictionary(f => Path.GetFileName(f.Path), f => f.Count);

        await Assert.That(Lines(found)).IsEqualTo(Lines(_textInStacks))
            .Because("use a Grid with ColumnDefinitions=\"Auto,*\" (rule 6 of code-health.md)");
    }

    /// <summary>Rule 7.</summary>
    [Test]
    public async Task A_test_neither_waits_by_time_nor_looks_at_the_clock()
    {
        var found = AppSources.Files("tests", ".cs")
            .Where(f => !f.Path.EndsWith("/CodeHealthTests.cs", StringComparison.Ordinal))
            .Select(f => (f.Path, Count: CodeLines(f.Text).Count(l => TimeInTest().IsMatch(l))))
            .Where(f => f.Count > 0)
            .ToDictionary(f => Path.GetFileName(f.Path), f => f.Count);
        var wrong = found.Where(f => f.Value > _timeInTests.GetValueOrDefault(f.Key)).Select(f => $"{f.Key}: {f.Value} lines, {_timeInTests.GetValueOrDefault(f.Key)} allowed")
            .Concat(_timeInTests.Where(f => found.GetValueOrDefault(f.Key) < f.Value).Select(f => $"{f.Key}: {found.GetValueOrDefault(f.Key)} lines now. Lower its number"));

        FailOn(wrong);
    }

    /// <summary>Rule 8.</summary>
    [Test]
    public async Task A_slice_uses_another_slice_only_in_a_listed_direction()
    {
        var used = AppFiles(".cs", ".axaml")
            .Select(f => (Slice: SliceFile().Match(f.Path).Groups["slice"].Value, f.Text))
            .Where(f => f.Slice.Length > 0)
            .SelectMany(f => CodeLines(f.Text).SelectMany(l => SliceNamed().Matches(l)).Select(m => (f.Slice, Uses: m.Groups["slice"].Value)))
            .Where(u => u.Uses != u.Slice)
            .GroupBy(u => u.Slice)
            .ToDictionary(g => g.Key, g => g.Select(u => u.Uses).Distinct().Order(StringComparer.Ordinal).ToArray());

        await Assert.That(Lines(used)).IsEqualTo(Lines(_slices))
            .Because("a new direction between slices is a decision: add it to the list with the change that needs it (rule 8 of code-health.md)");
    }

    /// <summary>Rule 8.</summary>
    [Test]
    public async Task Shared_code_uses_neither_the_shell_nor_a_slice()
    {
        var above = AppFiles(".cs", ".axaml")
            .Where(f => f.Path.Contains("/Shared/", StringComparison.Ordinal) && CodeLines(f.Text).Any(l => AboveShared().IsMatch(l)))
            .Select(f => f.Path);

        await Assert.That(string.Join('\n', above)).IsEqualTo(string.Join('\n', _sharedUsesAbove));
    }

    /// <summary>Fails with every line of <paramref name="wrong"/>: a collection's own message stops after ten.</summary>
    internal static void FailOn(IEnumerable<string> wrong)
    {
        var lines = string.Join('\n', wrong);
        if (lines.Length > 0)
        {
            Assert.Fail(lines);
        }
    }

    private static IEnumerable<(string Path, string Text)> AppFiles(params string[] extensions) =>
        AppSources.Folders().SelectMany(f => AppSources.Files(Path.GetRelativePath(AppSources.Root(), f), extensions));

    private static IEnumerable<string> CodeLines(string text) =>
        text.Split('\n').Select(l => l.TrimStart()).Where(l => !l.StartsWith("//", StringComparison.Ordinal));

    // "PullRequestDetailViewModel.Claude.cs" and "PullRequestDetailViewModel.cs" are one class; a view's code is its own.
    private static string ClassOf(string path) => Path.GetFileName(path) is var name && name.EndsWith(".axaml.cs", StringComparison.Ordinal) ? name[..^3] : name.Split('.')[0];

    private static string Lines<T>(Dictionary<string, T> found) =>
        string.Join('\n', found.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}: {(f.Value is string[] many ? string.Join(", ", many.Order(StringComparer.Ordinal)) : f.Value)}"));

    private static bool DerivesFromConnectionList(Type type)
    {
        for (var up = type.BaseType; up is not null; up = up.BaseType)
        {
            if (up.IsGenericType && up.GetGenericTypeDefinition() == typeof(ConnectionList<>))
            {
                return true;
            }
        }

        return false;
    }

    // Looks up from the text for what limits its width: a horizontal stack does not, a panel or a width of its own does.
    private static bool IsLongTextInStack(XElement text)
    {
        if (text.Name.LocalName is not ("TextBlock" or "SelectableTextBlock")
            || text.Attribute("MaxWidth") is not null
            || (text.Attribute("TextWrapping")?.Value is null or "NoWrap" && text.Attribute("TextTrimming")?.Value is null or "None"))
        {
            return false;
        }

        foreach (var up in text.Ancestors())
        {
            if (up.Name.LocalName == "StackPanel" && up.Attribute("Orientation")?.Value == "Horizontal")
            {
                return true;
            }

            if (up.Name.LocalName is "Grid" or "DockPanel" or "ScrollViewer" or "WrapPanel" or "DataTemplate" or "ControlTemplate"
                || up.Attribute("Width") is not null || up.Attribute("MaxWidth") is not null)
            {
                return false;
            }
        }

        return false;
    }

    [GeneratedRegex(@"\b[sS]ync\.Create\(", RegexOptions.CultureInvariant)]
    private static partial Regex SourceMade();

    [GeneratedRegex(@"(?:[<>]=|\bis(?: not)?|\band <) ?\(?(?:[<>]=? ?)?[2-5]\d\d\b", RegexOptions.CultureInvariant)]
    private static partial Regex StatusNumber();

    [GeneratedRegex(@"\bTask\.Delay\((?!Timeout\.Infinite)|\bThread\.Sleep\(|\bStopwatch\b|\.Elapsed\b|\bEnvironment\.TickCount|\bDateTime\.(?:Utc)?Now\b|\bSpinWait\b", RegexOptions.CultureInvariant)]
    private static partial Regex TimeInTest();

    [GeneratedRegex(@"/Features/(?<slice>\w+)/", RegexOptions.CultureInvariant)]
    private static partial Regex SliceFile();

    [GeneratedRegex(@"\bDevOpsDeck\.App\.Features\.(?<slice>\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex SliceNamed();

    [GeneratedRegex(@"\bDevOpsDeck\.App\.(?:Shell|Features)\b", RegexOptions.CultureInvariant)]
    private static partial Regex AboveShared();
}
