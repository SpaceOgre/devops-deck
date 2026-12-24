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
/// <param name="Confirm">Presses the dialog's own button, for "Create without the message".</param>
/// <param name="Open">Opens a tag in the browser.</param>
/// <param name="Time">The clock.</param>
/// <param name="MessageWasRefused">Whether Azure DevOps refused a tag with a message with this token before.</param>
public sealed record TagFormContext(
    TagReads Reads,
    string RepositoryName,
    Func<string?> ConnectionProblem,
    IDeployTargetSource Targets,
    Action Confirm,
    Action<string> Open,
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
    private readonly SelectionLoad _started = new();
    private readonly SelectionLoad _deploys = new();
    private IReadOnlyList<Build>? _startedRuns = [];
    private string? _startedBy;
    private IReadOnlyList<RunDeploy> _deploysNow = [];
    private string? _deploysOf;
    private string? _movedTo;
    private string? _movedText;
    private string? _messageRefusal;
    private bool _isMessageTyped;
    private bool _isSettingMessage;
    private bool _isBuilt;

    protected TagForm(TagFormContext context, string startBranch, Func<IEnumerable<string>, IReadOnlyList<string>> order)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        Branch = new TagBranchField(context.Reads, startBranch, order, context.Time, OnBranchChanged);
        Commit = new TagCommitPicker(context.Reads, context.Time, OnCommitChanged);
        _started.PropertyChanged += (_, _) => Shown();
        _deploys.PropertyChanged += (_, _) => Shown();
    }

    public string RepositoryName => _context.RepositoryName;

    protected TagReads Reads => _context.Reads;

    protected TimeProvider Time => _context.Time;

    public TagBranchField Branch { get; }

    public TagCommitPicker Commit { get; }

    /// <summary>The tag's name as it is chosen or typed; empty for none yet.</summary>
    public abstract string TagName { get; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    /// <summary>Under the message: what it needs.</summary>
    public string MessageNote => _context.MessageWasRefused
        ? $"Left empty: Azure DevOps refused a message with this token before. It needs {TokenScopes.TagMessages.Label}."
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
            if (_startedBy is null || _started.IsLoading)
            {
                return General;
            }

            var pipelines = WordText.Join([.. (_startedRuns ?? []).Select(r => r.Definition!.Name ?? "a pipeline").Distinct(StringComparer.Ordinal)]);
            return _startedRuns is null ? $"{General} What {_startedBy} started could not be read."
                : pipelines.Length == 0 ? $"{General} {_startedBy} started none that Azure DevOps still has."
                : $"{General} {_startedBy} started {pipelines}{(_deploysNow.Count == 0 ? string.Empty : ", which may deploy it to")}{(_deploysNow.Count == 0 ? "." : ":")}";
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
        ? new(TagName, commit.Id, Message.Trim())
        : null;

    /// <summary>The name of the tag that was created, or null.</summary>
    public string? Created { get; private set; }

    public override string? ScopeKey => Message.Trim().Length > 0 ? CreateGitTag.MessageScopeKey : CreateGitTag.ScopeKey;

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

    private TypedNames? Production => Commit.IsOpen ? null : TypedNames.For(_deploysNow.Where(d => d.IsProduction && d.Age != RunDeployAge.NotOlder).Select(d => d.Environment));

    public override string? RequiredName => Production?.Text;

    public override string RequiredNameOf => Production?.Of ?? "environment";

    public override string? Warning
    {
        get
        {
            if (Commit.IsOpen)
            {
                return null;
            }

            List<string?> lines = [_messageRefusal, _movedText];
            if (Commit.Chosen is not null && Commit.Build.IsDoubtful)
            {
                lines.Add($"{Commit.Build.Text(Time)}: the tag is created all the same.");
            }

            if (GitTagNames.Problem(TagName) is null)
            {
                lines.AddRange(NameNotes);
            }

            foreach (var deploy in _deploysNow.Where(d => d.IsProduction && d.Age != RunDeployAge.NotOlder))
            {
                lines.Add(deploy.Age == RunDeployAge.Older
                    ? $"{TagName} is older than what {deploy.Target} runs now, {deploy.Now}."
                    : $"{TagName} could not be compared with what {deploy.Target} runs now, {deploy.Now}: it may be older.");
            }

            var said = lines.OfType<string>().ToList();
            return said.Count == 0 ? null : string.Join('\n', said);
        }
    }

    /// <summary>What is odd about the name, though it is allowed.</summary>
    protected virtual IReadOnlyList<string> NameNotes => [];

    /// <summary>Why the name cannot be used beside git's rules (it is taken), or null.</summary>
    protected virtual string? NameProblem => null;

    /// <summary>What still has to be read before the tag may be created, or null.</summary>
    protected virtual string? ReadingProblem => null;

    public override string? Problem =>
        _context.ConnectionProblem()
        ?? (Commit.IsOpen ? null : NotReady);

    // Why the tag cannot be created yet.
    private string? NotReady => Branch.Problem
        ?? Commit.Error
        ?? (Commit.Chosen is null ? $"Reading the commits of {Branch.Branch}…" : null)
        ?? ReadingProblem
        ?? GitTagNames.Problem(TagName)
        ?? NameProblem
        ?? _deploys.Error
        ?? (_started.IsLoading || _deploysOf != DeploysKey ? "Reading what the tag may start…" : null);

    /// <summary>Starts the first reads: nothing was requested before the dialog.</summary>
    protected void Begin()
    {
        _isBuilt = true;
        SuggestMessage();
        Branch.Load();
    }

    /// <summary>The message a kind of tag starts with; empty for none.</summary>
    protected virtual string SuggestedMessage => string.Empty;

    /// <summary>After the name changed: its message, and what is compared with it.</summary>
    protected void NameChanged()
    {
        if (_isBuilt)
        {
            SuggestMessage();
            ReadDeploys();
            Shown();
        }
    }

    /// <summary>Reads what <paramref name="tag"/>, the last one of its kind, started: what the new one starts most likely.</summary>
    protected void ReadStartedBy(string tag)
    {
        _startedBy = tag;
        _started.Start(
            ct => Reads.StartedByAsync(tag, ct),
            runs =>
            {
                _startedRuns = runs;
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
                Branch.Text = value;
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
            Branch.Dispose();
            Commit.Dispose();
            _started.Dispose();
            _deploys.Dispose();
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

    [RelayCommand(CanExecute = nameof(OffersWithoutMessage))]
    private void CreateWithoutMessage()
    {
        Message = string.Empty;
        _context.Confirm();
    }

    [RelayCommand(CanExecute = nameof(OffersNewest))]
    private void TakeNewest()
    {
        var tip = _movedTo!;
        (_movedTo, _movedText) = (null, null);
        Commit.Show(Branch.Branch, tip);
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
        RequireSameConnection();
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
        switch (outcome.End)
        {
            case TagEnd.Created:
                Created = tag.Name;
                SuccessMessage = outcome.Text;
                FollowUp = new ActionFollowUp("Open", () => _context.Open(tag.Name));
                return;
            case TagEnd.MessageRefused:
                _messageRefusal = outcome.Text;
                AsksAgain = true;
                Shown();
                break;
        }

        throw outcome.Error is { } error
            ? new ActionFailedException(outcome.Text, error) { ReadAgain = outcome.End == TagEnd.Unsure }
            : new ActionFailedException(outcome.Text) { ReadAgain = true };
    }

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
        if (_deploysNow.Count == 0)
        {
            return;
        }

        var now = await _context.Targets.DeploysOfTagAsync(Reads.Connection, _startedRuns ?? [], tag.Name, tag.CommitId, _deploysNow.Any(d => d.IsProduction), cancellationToken);
        if (!now.SequenceEqual(_deploysNow))
        {
            throw new ActionNotSentException(
                $"Nothing was created: what runs where {tag.Name} is deployed changed since the dialog opened. Start again to see it: "
                + $"{WordText.Join([.. now.Select(d => $"{d.Target} runs {d.Now}")])}.");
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
            _movedTo = tip;
            _movedText = $"{branch} has moved: its newest commit is {TagCommit.Shorten(tip)} now, not {TagCommit.Shorten(tag.CommitId)}. "
                + $"Nothing was created yet. The button below still puts the tag on {TagCommit.Shorten(tag.CommitId)}.";
            Branch.Moved(branch, tip);
            Commit.Pin();
            AsksAgain = true;
            Shown();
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
            (_movedTo, _movedText) = (null, null);
            Commit.Show(Branch.Branch, Branch.Tip);
            OnBranchChosen();
            NameChanged();
        }

        Shown();
    }

    private void OnCommitChanged()
    {
        if (_isBuilt)
        {
            if (_movedTo is not null && Commit.Chosen?.Id == _movedTo)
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
    private string? DeploysKey => _startedRuns is { Count: > 0 } && NewTag is { } tag ? $"{tag.Name} {tag.CommitId}" : null;

    private void ReadDeploys()
    {
        var key = DeploysKey;
        if (key == _deploysOf)
        {
            return;
        }

        _deploysNow = [];
        _deploysOf = null;
        _deploys.Stop();
        if (key is null)
        {
            return;
        }

        var tag = NewTag!;
        _deploys.Start(
            ct => _context.Targets.DeploysOfTagAsync(Reads.Connection, _startedRuns ?? [], tag.Name, tag.CommitId, readNow: false, ct),
            deploys =>
            {
                (_deploysNow, _deploysOf) = (deploys, key);
                Shown();
            },
            "Could not read what the tag deploys");
    }
}
