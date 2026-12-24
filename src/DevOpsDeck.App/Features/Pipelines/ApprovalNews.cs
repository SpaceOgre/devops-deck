using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// "What is new" of the approval shown: for each version running where the stage deploys, what the version waiting has that
/// it lacks (<see cref="IApprovalContents"/>). Read once the selection has rested for <see cref="Rest"/> while the pane can
/// be seen, and only where a newer version comes for certain. It is there to read: no guard looks at it, and what could not
/// be read says so.
/// </summary>
public sealed partial class ApprovalNews : ObservableObject, IDisposable
{
    /// <summary>How long an approval stays selected before anything is read for it, so walking through the list sends nothing.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromSeconds(1);

    private readonly ActiveConnection _connection;
    private readonly IApprovalContents _contents;
    private readonly TimeProvider _time;
    private readonly AppVisibility _visibility;
    private TaskCompletionSource _hurry = new();
    private Guid? _id;
    private IReadOnlyList<(string Running, string Coming)> _pairs = [];
    // It waits to be shown before the rest starts; it rests: nothing is sent yet.
    private bool _waits;
    private bool _rests;

    public ApprovalNews(ActiveConnection connection, IApprovalContents contents, TimeProvider time, AppVisibility visibility)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _contents = contents ?? throw new ArgumentNullException(nameof(contents));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _visibility = visibility ?? throw new ArgumentNullException(nameof(visibility));
        _visibility.Changed += OnVisibilityChanged;
        Load.PropertyChanged += (_, _) => Changed();
    }

    /// <summary>Raised after what it shows, or whether its work items are open, changed.</summary>
    public event EventHandler? Shown;

    public SelectionLoad Load { get; } = new();

    /// <summary>What was read, one for each version running; empty before.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBlocks))]
    public partial IReadOnlyList<ApprovalNewsBlock> Blocks { get; private set; } = [];

    public bool HasBlocks => Blocks.Count > 0;

    /// <summary>Whether the work items are listed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText))]
    public partial bool IsOpen { get; set; }

    public string ToggleText => IsOpen ? "Hide them" : "Show them";

    /// <summary>Reading, why it could not be read, or that it is left out; null once it is there or when there is nothing to read.</summary>
    public string? Line => _pairs.Count == 0 || HasBlocks && Load.Error is null ? null
        : _contents.IsLeftOut(_connection) ? "What is new is left out: Azure DevOps refused to show the repositories."
        : Load.Error ?? "Reading what is new…";

    /// <summary>Whether there is anything to say.</summary>
    public bool HasAny => _pairs.Count > 0;

    /// <summary>Whether the pane it is on is shown: nothing is read while it is not.</summary>
    public bool IsShown
    {
        get;
        set
        {
            field = value;
            FollowShown();
        }
    } = true;

    /// <summary>When the coming version was tagged, once read.</summary>
    public DateTimeOffset? TaggedAt(string version) => Blocks.FirstOrDefault(b => b.Contents.Coming == version)?.Contents.ComingTagged;

    /// <summary>The approval shown, or what is known of it changed.</summary>
    public void Follow(ApprovalSnapshot? approval)
    {
        if (approval?.Id != _id)
        {
            _id = approval?.Id;
            Forget();
            IsOpen = false;
        }

        // While the approval is not read in full its targets may be old: what was read stays, nothing new is asked.
        if (approval is null || approval.Status != ApproverStatus.Pending || approval.Details != ApprovalReadState.Read)
        {
            return;
        }

        var pairs = PairsOf(approval);
        if (!pairs.SequenceEqual(_pairs))
        {
            Forget();
            _pairs = pairs;
            _waits = pairs.Count > 0;
            FollowShown();
        }
    }

    /// <summary>The versions to compare: where the target is known, both sides are tags of the profile's versions, and the coming one is newer.</summary>
    public static IReadOnlyList<(string Running, string Coming)> PairsOf(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return [.. approval.Targets
            .Where(t => t is { HasContents: true, Change: ApprovalChange.Newer, Now.IsVersion: true, Comes.IsVersion: true })
            .Select(t => (t.Now!.Label, t.Comes!.Label))
            .Distinct()];
    }

    /// <summary>F5: the work items again; false when nothing was read for this approval, or a read started since.</summary>
    public bool ReadAgain(long since)
    {
        if (_pairs.Count == 0 || _waits || _contents.IsLeftOut(_connection) || Load.StartedSince(since))
        {
            return false;
        }

        Start(again: true);
        return true;
    }

    /// <summary>Reads at once what waits for the rest, and completes when it is in.</summary>
    public Task WhenReadAsync()
    {
        _hurry.TrySetResult();
        return Load.Loaded;
    }

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    partial void OnIsOpenChanged(bool value) => Shown?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _visibility.Changed -= OnVisibilityChanged;
        Load.Dispose();
    }

    private void OnVisibilityChanged(object? sender, EventArgs e) => FollowShown();

    private void Forget()
    {
        _pairs = [];
        (_waits, _rests) = (false, false);
        Load.Stop();
        Blocks = [];
        Changed();
    }

    // Shown: the rest starts. Hidden during the rest: nothing is sent, and it starts anew once shown again.
    private void FollowShown()
    {
        var isSeen = IsShown && _visibility.IsWindowVisible;
        if (_rests && !isSeen)
        {
            (_waits, _rests) = (true, false);
            Load.Stop();
        }

        if (_waits && isSeen && !_contents.IsLeftOut(_connection))
        {
            _waits = false;
            Start(again: false);
        }

        Changed();
    }

    private void Start(bool again)
    {
        var pairs = _pairs;
        var rests = !again && !pairs.All(p => _contents.IsKept(_connection, p.Running, p.Coming));
        _rests = rests;
        _hurry = new TaskCompletionSource();
        var hurry = _hurry.Task;
        Load.Start(
            async ct =>
            {
                if (rests)
                {
                    await Task.WhenAny(Task.Delay(Rest, _time, ct), hurry);
                    ct.ThrowIfCancellationRequested();
                    _rests = false;
                }

                var read = new List<ApprovalNewsBlock>();
                foreach (var (running, coming) in pairs)
                {
                    read.Add(new ApprovalNewsBlock(await _contents.ReadAsync(_connection, running, coming, again, ct), pairs.Count > 1));
                }

                return read;
            },
            read =>
            {
                Blocks = read;
                Changed();
            },
            "What is new could not be read");
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Line));
        OnPropertyChanged(nameof(HasAny));
        Shown?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>What is new over one running version, in words.</summary>
/// <param name="Contents">What was read.</param>
/// <param name="NamesRunning">Whether it says over which version: the stage deploys where several run.</param>
public sealed partial class ApprovalNewsBlock(ApprovalContents contents, bool namesRunning) : ObservableObject
{
    public ApprovalContents Contents { get; } = contents;

    /// <summary><c>8 work items and 10 commits are new</c>.</summary>
    public string Title { get; } = !contents.Read ? contents.Problem! : (namesRunning ? $"Over {contents.Running}: " : string.Empty) + TitleOf(contents);

    /// <summary>How many of each type, by its name in Azure DevOps: <c>User Story 3, Task 3, Bug 2</c>.</summary>
    public string? Types { get; } = Line(contents.Items.Where(i => i.IsNew)
        .GroupBy(i => i.Type, StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
        .Select(g => $"{g.Key} {Number(g.Count())}"));

    /// <summary>What was left out, since the running version has it too.</summary>
    public string? Already { get; } = contents.AlreadyThere.Count == 0 ? null
        : $"Already in {contents.Running}: {string.Join(", ", contents.AlreadyThere.Select(Number))}";

    public string? Problem { get; } = contents.Read ? contents.Problem : null;

    public bool HasItems => Contents.Items.Count > 0;

    /// <summary>The work items as links of the pane, while they are listed.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CursorItem> Links { get; internal set; } = [];

    private static string TitleOf(ApprovalContents contents)
    {
        var commits = contents.MayHaveMoreCommits ? $"at least {WordText.Count(contents.Commits, "commit")}" : WordText.Count(contents.Commits, "commit");
        var items = contents.Items.Count(i => i.IsNew);
        return contents.Commits == 0 ? "No commit is new"
            : items > 0 ? $"{WordText.Count(items, "work item")} and {commits} are new"
            : $"{WordText.Capital(commits)} {(contents.Commits == 1 && !contents.MayHaveMoreCommits ? "is" : "are")} new"
                + (contents.Problem is null && contents.AlreadyThere.Count == 0 ? ", linked to no work item" : string.Empty);
    }

    private static string? Line(IEnumerable<string> parts) => string.Join(", ", parts) is { Length: > 0 } line ? line : null;

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
