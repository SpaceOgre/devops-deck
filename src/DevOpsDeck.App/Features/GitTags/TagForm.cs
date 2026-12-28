using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using StatusKind = DevOpsDeck.App.Shared.Design.StatusKind;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>What a tag dialog works with.</summary>
/// <param name="Reads">The repository's reads, over the connection the tag is sent with.</param>
/// <param name="RepositoryName">The repository as it is shown.</param>
/// <param name="ConnectionProblem">Why nothing may be sent any more (the connection or the profile changed), or null.</param>
/// <param name="Targets">What a deploy pipeline that the tag starts would replace.</param>
/// <param name="Confirm">What the dialog's own button does, for "Create without the message".</param>
/// <param name="Open">Opens a repository's tag in the browser.</param>
/// <param name="Time">The clock.</param>
/// <param name="MessageWasRefused">Whether Azure DevOps refused a tag with a message with this token before.</param>
public sealed record TagFormContext(
    TagReads Reads,
    string RepositoryName,
    Func<string?> ConnectionProblem,
    IDeployTargetSource Targets,
    ICommand Confirm,
    Action<string, string> Open,
    TimeProvider Time,
    bool MessageWasRefused);

/// <summary>
/// The dialog that creates a tag: the branch, the commit on it (its newest, or one that is chosen), the name and a message that
/// can be left out. It is the confirm too, so it says everything that will happen above its button. What can have changed since
/// is read once more right before the one request is sent (<see cref="CreateGitTag"/>), and it asks again only when the branch
/// has moved or a message was refused.
/// </summary>
public abstract partial class TagForm : ActionForm, IDisposable
{
    private readonly TagFormContext _context;
    private readonly ITagDeploys _targets;
    private readonly SelectionLoad _started = new();
    private readonly SelectionLoad _deploys = new();
    private IReadOnlyList<RepositoryTag>? _tagsThere;
    private bool _areAllTagsRead;
    // The earlier tags of the name as it is now, and what was read of them, or is being read.
    private EarlierTagChoice? _earlier;
    private TagStarts? _startedRuns;
    // Why the earlier tags do not show that a tag like this starts nothing; null when they do. Read with _startedRuns.
    private string? _notShown;
    private IReadOnlyList<RunDeploy> _deploysNow = [];
    private string? _deploysOf;
    private string? _movedTo;
    private string? _movedFrom;
    private string? _movedText;
    private string? _deploysText;
    private string? _messageRefusal;
    private bool _withoutMessage;
    private bool _couldConfirm;
    private bool _isMessageTyped;
    private bool _isSettingMessage;
    private bool _isBuilt;

    protected TagForm(TagFormContext context, string startBranch)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        (Reads, RepositoryName) = (context.Reads, context.RepositoryName);
        _targets = context.Targets.TagDeploysOf(Reads.Connection);
        (Branch, Commit) = FieldsOf(startBranch);
        _started.PropertyChanged += (_, _) => Shown();
        _deploys.PropertyChanged += (_, _) => Shown();
        context.Confirm.CanExecuteChanged += OnCanConfirmChanged;
    }

    public string RepositoryName { get; private set; }

    protected TagReads Reads { get; private set; }

    protected TimeProvider Time => _context.Time;

    public TagBranchField Branch { get; private set; }

    public TagCommitPicker Commit { get; private set; }

    /// <summary>The tag's name as it is chosen or typed; empty for none yet.</summary>
    public abstract string TagName { get; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    /// <summary>Under the message: what it needs.</summary>
    public string MessageNote => _context.MessageWasRefused
        ? $"Left empty: Azure DevOps refused a message with this token before. It most likely needs {TokenScopes.TagMessages.Label}."
        : $"Only a message needs the token scope {TokenScopes.TagMessages.Label}.";

    /// <summary>What the commit is, under its field: its build, and what a kind of tag adds.</summary>
    public virtual string? CommitNote => null;

    /// <summary>The chosen commit's build in words: <c>Build passed 10:12</c>.</summary>
    public string? BuildText => Commit.Chosen is null ? null : Commit.Build.Text(Time);

    public StatusKind BuildStatus => TagCommitRow.StatusOf(Commit.Build);

    /// <summary>What happens, whole: the tag, the repository, the commit with its branch, and the message or that there is none.</summary>
    public string SummaryText => NewTag is not { } tag ? "Choose a name and a commit to see what will be created."
        : $"Creates the tag {tag.Name} in {RepositoryName}, on commit {Commit.Chosen!.ShortId} \"{Commit.Chosen.Title}\" of {Branch.Branch}"
            + (tag.HasMessage ? $", with the message \"{WordText.FirstLine(tag.Message)}\"{(tag.Message.Contains('\n', StringComparison.Ordinal) ? " and the lines under it" : string.Empty)}." : ", without a message.");

    /// <summary>What the tag may start: always that it may, and the pipelines where that is known.</summary>
    public string StartsText
    {
        get
        {
            const string General = "Pipelines that start on a new tag will start.";
            if (_started.IsLoading || _deploys.IsLoading)
            {
                return $"{General} {ReadingStarts}";
            }

            if (_startedRuns is not { } started)
            {
                return General;
            }

            var pipelines = WordText.Join([.. started.Runs.Select(r => r.Definition!.Name ?? "a pipeline").Distinct(StringComparer.Ordinal)]);
            var text = started is TagStarts.Unread ? $"What {started.Tag} started could not be read."
                : pipelines.Length > 0 ? $"{started.Tag} started {pipelines}"
                : _earlier!.Alike.Count == 0 ? "There is no earlier tag to tell which."
                : $"{WordText.Join(_earlier.Alike)} started none that Azure DevOps still has.";
            if (StartsNothing)
            {
                text = $"{WordText.Join(_earlier!.Judged)} started nothing.";
            }

            var isOpen = pipelines.Length > 0;
            return $"{General} {text}" + (_deploysNow.Count == 0 ? isOpen ? "." : string.Empty
                : started.IsAll ? ", which may deploy it to:"
                : $"{(isOpen ? "." : string.Empty)} It is not known what it deploys. By the profile it may be:");
        }
    }

    /// <summary>Where a pipeline that starts may deploy it, and what runs there now, a line each.</summary>
    public IReadOnlyList<string> DeployLines =>
        [.. _deploysNow.Select(d => $"{d.Target}: runs {d.Now} now{(d.InFlight is { } other ? $", has {other}" : string.Empty)}")];

    /// <summary>The offer after a message was refused: the same tag without it.</summary>
    public bool OffersWithoutMessage => _messageRefusal is not null && Message.Length > 0;

    /// <summary>The offer after the branch moved: its newest commit instead.</summary>
    public bool OffersNewest => _movedTo is not null;

    public string NewestText => $"Take the newest, {TagCommit.Shorten(_movedTo ?? string.Empty)}";

    /// <summary>The tag as chosen, or null while something is missing.</summary>
    public NewTag? NewTag => Commit.Chosen is { } commit && Branch.Branch is not null && GitTagNames.Problem(TagName) is null
        ? new(TagName, commit.Id, SentMessage)
        : null;

    private const string ReadingStarts = "Reading what the tag may start…";

    private string SentMessage => _withoutMessage ? string.Empty : NewTag.Clean(Message);

    /// <summary>Whether the dialog is open again, with a button that was not there before: the message box takes the keyboard then.</summary>
    public bool IsAskedAgain => OffersWithoutMessage || OffersNewest || _deploysText is not null;

    /// <summary>Why "Create without the message" cannot be pressed yet, or null.</summary>
    public string? WithoutMessageNote => !OffersWithoutMessage || _context.Confirm.CanExecute(null) ? null
        : Problem ?? (RequiredName is { } name ? $"Type {name} below first." : null);

    /// <summary>The name of the tag that was created, or null.</summary>
    public string? Created { get; private set; }

    public override string? ScopeKey => SentMessage.Length > 0 ? CreateGitTag.MessageScopeKey : CreateGitTag.ScopeKey;

    public override IReadOnlyList<WriteRequest> Requests => NewTag is { } tag ? [CreateGitTag.Request(Reads.Connection, Reads.Repository, tag)] : [];

    public override string Subject => $"{RepositoryName} · {TagName}";

    // The fields say it.
    public override string? ShownSubject => null;

    /// <summary>A key alone never creates a tag: Enter does nothing on the button, wherever the focus is.</summary>
    public override bool ConfirmsOnEnter => false;

    public override string? ConfirmText => GitTagNames.Problem(TagName) is null ? $"Create {TagName}" : "Create the tag";

    /// <summary>While a commit is chosen the dialog's button takes it; nothing can be sent then.</summary>
    public override string? ReviewText => Commit.IsOpen ? Commit.UseText : null;

    public override void Review()
    {
        if (Commit.IsOpen && Commit.UseCommand.CanExecute(null))
        {
            Commit.UseCommand.Execute(null);
        }
    }

    public override bool IsDestructive => !Commit.IsOpen && _deploysNow.Any(d => d.IsProduction);

    // The earlier tags show that one like this starts nothing: what the profile says it may deploy asks for no name.
    private bool StartsNothing => _startedRuns is not null && _notShown is null;

    private TypedNames? Production => Commit.IsOpen || StartsNothing ? null : TypedNames.For(Doubtful.Select(d => d.Environment));

    // Production that the tag may put something over that is older, or cannot be compared.
    private IEnumerable<RunDeploy> Doubtful => _deploysNow.Where(d => d.IsProduction && d.Age != RunDeployAge.NotOlder);

    public override string? RequiredName => Production?.Text;

    public override string RequiredNameOf => Production?.Of ?? "environment";

    public override string? RequiredNameWhy => RequiredName is null ? null
        : _startedRuns is { SawDeploy: true, Tag: { } tag } ? $"Asked because {tag}'s pipelines may deploy it there."
        : $"Asked because it is not known what it deploys: {_notShown}.";

    public override string? Warning
    {
        get
        {
            if (Commit.IsOpen)
            {
                return null;
            }

            List<string?> lines = [_messageRefusal, _movedText, _deploysText, Commit.Notice, .. CommitNotes];
            if (Commit.Chosen is not null && Commit.Build.IsDoubtful)
            {
                lines.Add($"{Commit.Build.Text(Time)}: the tag is created all the same.");
            }

            if (GitTagNames.Problem(TagName) is null)
            {
                lines.AddRange(NameNotes);
            }

            foreach (var deploy in Doubtful)
            {
                lines.Add(deploy.Age == RunDeployAge.Older
                    ? $"{TagName} is older than what {deploy.Target} runs now, {deploy.Now}."
                    : $"{TagName} could not be compared with what {deploy.Target} runs now, {deploy.Now}: it may be older.");
            }

            if (StartsNothing && Doubtful.Any())
            {
                lines.Add($"{WordText.Join(_earlier!.Judged)} started nothing, so no name is asked for.");
            }

            var said = lines.OfType<string>().ToList();
            return said.Count == 0 ? null : string.Join('\n', said);
        }
    }

    /// <summary>What to know of the chosen commit beside its build.</summary>
    protected virtual IReadOnlyList<string> CommitNotes =>
        Commit.ChosenTags is { Count: > 0 } tags ? [$"{Commit.Chosen!.ShortId} has the tag {WordText.Join(tags)} already."] : [];

    /// <summary>What is odd about the name, though it is allowed.</summary>
    protected virtual IReadOnlyList<string> NameNotes => [];

    /// <summary>Why the name cannot be used beside git's rules (it is taken), or null.</summary>
    protected virtual string? NameProblem => null;

    /// <summary>What still has to be read before the tag may be created, or null.</summary>
    protected virtual string? ReadingProblem => null;

    public override string? Problem =>
        _context.ConnectionProblem()
        ?? (Commit.IsOpen ? null : NotReady);

    /// <summary>Why there is no repository to tag yet, or null.</summary>
    protected virtual string? RepositoryProblem => null;

    // Why the tag cannot be created yet.
    private string? NotReady => RepositoryProblem
        ?? Branch.Problem
        ?? Commit.Error
        ?? (Commit.Chosen is not null ? null : Commit.IsLoading ? $"Reading the commits of {Branch.Branch}…" : "Choose a commit.")
        ?? ReadingProblem
        ?? GitTagNames.Problem(TagName)
        ?? NameProblem
        ?? MessageProblem
        ?? _deploys.Error
        ?? (_startedRuns is null || _started.IsLoading || _deploysOf != DeploysKey ? ReadingStarts : null);

    private string? MessageProblem => SentMessage.Length is var length && length > NewTag.MaxMessage
        ? string.Create(CultureInfo.InvariantCulture, $"The message has {length:N0} characters, and it may have {NewTag.MaxMessage:N0}: shorten it.")
        : null;

    /// <summary>Starts the repository's first reads: nothing was requested before the dialog.</summary>
    protected void Begin()
    {
        _isBuilt = true;
        SuggestMessage();
        ReadEarlier(TimeSpan.Zero);
        Branch.Load();
    }

    /// <summary>The branches in the order they are offered.</summary>
    protected abstract IReadOnlyList<string> OrderBranches(IEnumerable<string> names);

    /// <summary>
    /// Another repository of the same project, read with <paramref name="reads"/>: its branch and commit are chosen anew, and
    /// nothing said of the one before stays. <paramref name="commit"/> is the one the dialog is opened for, or null for the newest.
    /// </summary>
    protected void UseRepository(TagReads reads, string name, string startBranch, string? commit)
    {
        ArgumentNullException.ThrowIfNull(reads);
        var (branch, picker) = (Branch, Commit);
        _isBuilt = false;
        _started.Stop();
        _deploys.Stop();
        (Reads, RepositoryName) = (reads, name);
        (_tagsThere, _earlier, _startedRuns, _deploysNow, _deploysOf) = (null, null, null, [], null);
        (_movedTo, _movedText, _deploysText, _messageRefusal) = (null, null, null, null);
        (Branch, Commit) = FieldsOf(startBranch);
        Commit.Want(commit);
        branch.Dispose();
        picker.Dispose();
    }

    private (TagBranchField Branch, TagCommitPicker Commit) FieldsOf(string startBranch) =>
        (new(Reads, startBranch, OrderBranches, Time, OnBranchChanged), new(Reads, Time, OnCommitChanged));

    /// <summary>The message a kind of tag starts with; empty for none.</summary>
    protected virtual string SuggestedMessage => string.Empty;

    /// <summary>Whether the name is being set by <see cref="Fill"/>: not typed, so nothing more of it is waited for.</summary>
    protected bool IsFilling { get; set; }

    /// <summary>How long to wait for more of a name.</summary>
    protected TimeSpan TypingPause => IsFilling ? TimeSpan.Zero : TagCommitPicker.Pause;

    /// <summary>After the name changed: its message, and what is compared with it, after <paramref name="pause"/> while it is typed.</summary>
    protected void NameChanged(TimeSpan pause = default)
    {
        if (_isBuilt)
        {
            SuggestMessage();
            ReadEarlier(pause);
            ReadDeploys(pause);
            Shown();
        }
    }

    /// <summary>The repository's tags, once they are read: the new one is compared with some of them.</summary>
    /// <param name="areAllTagsRead">Whether these are all of the repository's tags.</param>
    protected void ShowEarlier(IReadOnlyList<RepositoryTag> tags, bool areAllTagsRead)
    {
        ArgumentNullException.ThrowIfNull(tags);
        (_tagsThere, _areAllTagsRead, _earlier) = (tags, areAllTagsRead, null);
        ReadEarlier(TimeSpan.Zero);
    }

    // What the tags that the name is compared with started: most likely what the new one starts. Read again when another
    // name is compared with others, after the pause while it is typed. When they started nothing it also reads when they
    // were made (TagTyping), and the answer counts only with that. Until then nothing is known of the name.
    private void ReadEarlier(TimeSpan pause)
    {
        if (_tagsThere is not { } tags || GitTagNames.Problem(TagName) is not null)
        {
            return;
        }

        var choice = EarlierTagChoice.Of(TagName, tags.Select(t => t.Name), Reads.Connection.Profile.Versioning?.Tag);
        if (choice.Same(_earlier))
        {
            return;
        }

        var (reads, areAll) = (Reads, _areAllTagsRead);
        var judged = choice.Judged.Select(name => tags.First(t => t.Name == name)).ToList();

        // What the tags before started says nothing of a name of another kind, nor does where that deploys.
        (_earlier, _startedRuns) = (choice, null);
        ReadDeploys();
        _started.Start(
            async ct =>
            {
                if (pause > TimeSpan.Zero)
                {
                    await Task.Delay(pause, Time, ct);
                }

                var (starts, runs) = await reads.EarlierAsync(choice, ct);
                IReadOnlyList<DateTimeOffset?> made = runs is EarlierRuns.Quiet && areAll && judged.Count >= TagReads.EarlierTags
                    ? await reads.MadeAsync(judged, ct)
                    : new DateTimeOffset?[judged.Count];
                return (Starts: starts, Runs: runs, Made: made);
            },
            read =>
            {
                _startedRuns = read.Starts;
                _notShown = TagTyping.WhyNotShown(read.Runs, areAll, read.Made, choice.Alike.Count, Time.GetUtcNow());
                ReadDeploys();
                Shown();
            },
            "Could not read what the last tag started");
    }

    /// <summary>After the chosen commit changed.</summary>
    protected virtual void OnCommitChosen()
    {
    }

    /// <summary>After another branch was chosen.</summary>
    protected virtual void OnBranchChosen()
    {
    }

    public override bool TakesEscape()
    {
        if (!Commit.IsOpen)
        {
            return false;
        }

        Commit.Close();
        return true;
    }

    /// <summary><c>branch:release/2.8</c>, <c>commit:b7e1c2d3</c>, <c>message:…</c> and <c>commits</c>, which opens the list.</summary>
    public override bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (string.Equals(name, "commits", StringComparison.OrdinalIgnoreCase))
        {
            if (!Commit.OpenCommand.CanExecute(null))
            {
                return false;
            }

            Commit.OpenCommand.Execute(null);
            return true;
        }

        var colon = name.IndexOf(':', StringComparison.Ordinal);
        var value = colon < 0 ? string.Empty : name[(colon + 1)..].Trim();
        switch (colon < 0 ? null : name[..colon].Trim().ToUpperInvariant())
        {
            case "BRANCH":
                Branch.Choose(value);
                return true;
            case "COMMIT":
                return Commit.Choose(value);
            case "MESSAGE":
                Message = value;
                return true;
            default:
                return false;
        }
    }

    public override async Task WhenCheckedAsync()
    {
        await Branch.WhenLoadedAsync();
        await Commit.WhenLoadedAsync();
        await _started.Loaded;
        await _deploys.Loaded;
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _context.Confirm.CanExecuteChanged -= OnCanConfirmChanged;
            Branch.Dispose();
            Commit.Dispose();
            _started.Dispose();
            _deploys.Dispose();
            _targets.Dispose();
        }
    }

    /// <summary>Raises everything the dialog shows of the form.</summary>
    protected void Shown()
    {
        OnPropertyChanged(string.Empty);
        ChoicesChanged();
        CreateWithoutMessageCommand.NotifyCanExecuteChanged();
        TakeNewestCommand.NotifyCanExecuteChanged();
    }

    private bool CanCreateWithoutMessage() => OffersWithoutMessage && _context.Confirm.CanExecute(null);

    // The message stays in its box: it is left out of this one request only.
    [RelayCommand(CanExecute = nameof(CanCreateWithoutMessage))]
    private void CreateWithoutMessage()
    {
        _withoutMessage = true;
        _context.Confirm.Execute(null);
    }

    private void OnCanConfirmChanged(object? sender, EventArgs e)
    {
        // The button follows the form too: told once for each change, or the two would never stop.
        var can = _context.Confirm.CanExecute(null);
        if (can == _couldConfirm)
        {
            return;
        }

        _couldConfirm = can;
        CreateWithoutMessageCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(WithoutMessageNote));
    }

    // The dialog opens again, as it was left: nothing is left out until it is asked for again.
    private void AskAgain()
    {
        _withoutMessage = false;
        AsksAgain = true;
        Shown();
    }

    [RelayCommand(CanExecute = nameof(OffersNewest))]
    private void TakeNewest()
    {
        var tip = _movedTo!;
        (_movedTo, _movedText) = (null, null);
        Commit.TakeNewest(tip);
    }

    partial void OnMessageChanged(string value)
    {
        _isMessageTyped |= !_isSettingMessage;
        if (value.Trim().Length == 0)
        {
            _messageRefusal = null;
        }

        Shown();
    }

    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        var tag = NewTag!;
        var branch = Branch.Branch!;
        var repository = RepositoryName;
        RequireSameConnection();
        _deploysText = null;
        await RequireSameDeploysAsync(tag, cancellationToken);
        try
        {
            if (await Reads.NamedAsync(tag.Name, cancellationToken) is { } there)
            {
                throw new ActionNotSentException(CreateGitTag.ExistsText(there, await ByAsync(there, cancellationToken)));
            }

            await RequireOnBranchAsync(tag, branch, cancellationToken);
        }
        catch (AdoApiException ex)
        {
            throw new ActionNotSentException($"Nothing was created: what is there now could not be read again. {ex.Message}", ex);
        }

        RequireSameConnection();
        var outcome = await CreateGitTag.SendAsync(Reads, tag, cancellationToken);
        if (outcome is TagOutcome.MessageRefused message)
        {
            _messageRefusal = message.Text;
            AskAgain();
        }

        // An expression, so that the compiler asks what another outcome is.
        var failure = outcome switch
        {
            TagOutcome.Created => null,
            TagOutcome.MessageRefused refused => Failed(refused.Text, refused.Error, readAgain: false),
            TagOutcome.Refused refused => Failed(refused.Text, refused.Error, readAgain: refused.Error is null),
            TagOutcome.Unsure unsure => Failed(unsure.Text, unsure.Error, readAgain: true),
        };
        if (failure is not null)
        {
            throw failure;
        }

        Created = tag.Name;
        SuccessMessage = outcome.Text;
        FollowUp = new ActionFollowUp("Open", () => _context.Open(repository, tag.Name));
    }

    private static ActionFailedException Failed(string text, AdoApiException? error, bool readAgain) =>
        error is null ? new(text) { ReadAgain = readAgain } : new(text, error) { ReadAgain = readAgain };

    private void RequireSameConnection()
    {
        if (_context.ConnectionProblem() is { } problem)
        {
            throw new ActionNotSentException($"Nothing was created: {problem}");
        }
    }

    // Production is read right then; elsewhere only when it was read more than a minute ago.
    private async Task RequireSameDeploysAsync(NewTag tag, CancellationToken cancellationToken)
    {
        var started = _startedRuns!;
        if (started is TagStarts.Unread && await Reads.StartedByAsync(_earlier!.Alike, cancellationToken) is TagStarts.Looked read)
        {
            _startedRuns = started = read;
        }

        var now = await _targets.ReadAsync(started.Runs, started.IsAll, tag.Name, tag.CommitId, _deploysNow.Any(d => d.IsProduction), cancellationToken);
        if (!now.SequenceEqual(_deploysNow))
        {
            // Shown as it is now, and asked again: what was agreed to is not what would happen.
            _deploysNow = now;
            _deploysText = $"Nothing was created yet: what {tag.Name} deploys, or what runs there, is not what this dialog said before. Look at it below, and create the tag if it is still right.";
            AskAgain();
            throw new ActionNotSentException(_deploysText);
        }
    }

    // The branch as it is now holds the commit, and its newest commit is still the one that was meant.
    private async Task RequireOnBranchAsync(NewTag tag, string branch, CancellationToken cancellationToken)
    {
        if (await Reads.TipAsync(branch, cancellationToken) is not { } tip)
        {
            throw new ActionNotSentException($"Nothing was created: there is no branch {branch} any more.");
        }

        if (tip == tag.CommitId)
        {
            return;
        }

        if (!await Reads.IsOnAsync(tag.CommitId, tip, cancellationToken))
        {
            throw new ActionNotSentException($"Nothing was created: {TagCommit.Shorten(tag.CommitId)} is not on {branch} any more.");
        }

        if (Commit.FollowsTip)
        {
            (_movedTo, _movedFrom) = (tip, tag.CommitId);
            _movedText = $"{branch} has moved: its newest commit is {TagCommit.Shorten(tip)} now, not {TagCommit.Shorten(tag.CommitId)}. "
                + $"Nothing was created yet. The button below still puts the tag on {TagCommit.Shorten(tag.CommitId)}.";
            Branch.Moved(branch, tip);
            Commit.Moved(tip);
            AskAgain();
            throw new ActionNotSentException(_movedText);
        }
    }

    // Who created a tag with a message, and when; a tag without one does not say.
    private async Task<string?> ByAsync(RepositoryTag there, CancellationToken cancellationToken)
    {
        if (!there.IsAnnotated)
        {
            return null;
        }

        try
        {
            var tag = await Reads.Connection.Git.GetAnnotatedTagAsync(Reads.Connection.Project, Reads.Repository, there.ObjectId, cancellationToken);
            return tag.TaggedBy is { Name: { Length: > 0 } name } by ? $", created by {name}{(by.Date is { } at ? $" {TimeText.Ago(at, Time.GetUtcNow())}" : string.Empty)}" : null;
        }
        catch (AdoApiException)
        {
            return null;
        }
    }

    private void OnBranchChanged()
    {
        // Raised while the fields are being built, too.
        if (!_isBuilt)
        {
            return;
        }

        if (Branch.Branch != Commit.Branch)
        {
            (_movedTo, _movedText, _deploysText) = (null, null, null);
            Commit.Show(Branch.Branch, Branch.Tip);
            OnBranchChosen();
            NameChanged();
        }
        else if (Branch.Branch is null)
        {
            // Only now it may be known that there is no such branch.
            OnBranchChosen();
        }

        Shown();
    }

    private void OnCommitChanged()
    {
        if (_isBuilt)
        {
            // Another commit than the one it was said of, the newest or a third: chosen by the person, so nothing is left to ask.
            if (_movedTo is not null && Commit.Chosen is { } chosen && chosen.Id != _movedFrom)
            {
                (_movedTo, _movedText) = (null, null);
            }

            OnCommitChosen();
            ReadDeploys();
            Shown();
        }
    }

    private void SuggestMessage()
    {
        if (_isMessageTyped || _context.MessageWasRefused)
        {
            return;
        }

        _isSettingMessage = true;
        Message = SuggestedMessage;
        _isSettingMessage = false;
    }

    // What was compared last is of this name and commit; nothing to compare without them, or without a pipeline.
    private string? DeploysKey => _startedRuns is not null && NewTag is { } tag ? $"{tag.Name} {tag.CommitId}" : null;

    private void ReadDeploys(TimeSpan pause = default)
    {
        var key = DeploysKey;
        if (key is not null && key == _deploysOf)
        {
            return;
        }

        // It was said of another name or commit.
        _deploysText = null;
        _deploysNow = [];
        _deploysOf = null;
        _deploys.Stop();
        if (key is null)
        {
            return;
        }

        var (tag, started) = (NewTag!, _startedRuns!);
        _deploys.Start(
            async ct =>
            {
                await Task.Delay(pause, Time, ct);
                return await _targets.ReadAsync(started.Runs, started.IsAll, tag.Name, tag.CommitId, readNow: false, ct);
            },
            deploys =>
            {
                (_deploysNow, _deploysOf) = (deploys, key);
                Shown();
            },
            "Could not read what the tag deploys");
    }
}
