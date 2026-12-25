using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>Something both changed, with the person's answer: none until they give it.</summary>
public sealed partial class GroupClashRow(GroupClash clash, Action chosen) : ObservableObject
{
    public GroupClash Clash { get; } = clash;

    /// <summary>True: mine. False: theirs. Null: not answered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TakesTheirs), nameof(TakesMine))]
    public partial bool? IsMine { get; private set; }

    public bool TakesTheirs => IsMine == false;

    public bool TakesMine => IsMine == true;

    [RelayCommand]
    internal void UseTheirs() => Choose(false);

    [RelayCommand]
    internal void UseMine() => Choose(true);

    private void Choose(bool isMine)
    {
        IsMine = isMine;
        chosen();
    }
}

/// <summary>
/// The Edit dialog of one variable group: its name, description and variables, then a review of every change, then Save. When
/// somebody else changed the group meanwhile nothing is saved: the dialog shows what they did, and lays only this person's
/// changes on it when asked. Everything typed is in memory only and gone when the dialog closes; a secret already once it is sent.
/// </summary>
public sealed partial class EditGroupForm : ActionForm, ITableForm, IDisposable
{
    private readonly ActiveConnection _connection;
    private readonly ITextClipboard _clipboard;
    private readonly TimeProvider _clock;
    private GroupState _group;
    private GroupState? _theirs;
    private bool _wasUnanswered;

    // What was sent without an answer and was not seen there yet: each may have arrived, or still arrive. No secret's value is in it.
    private readonly List<Unanswered> _unanswered = [];
    private bool _isSaved;

    private sealed record Unanswered(System.Text.Json.Nodes.JsonObject Meant, GroupEdits Edits)
    {
        public override string ToString() => "Unanswered save";
    }

    private string? _blocked;
    private string? _notice;
    private bool _filling;
    private bool _asksToClose;

    /// <param name="connection">The connection it is saved with.</param>
    /// <param name="group">The group, read for this dialog.</param>
    /// <param name="clipboard">Takes the review's copy.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="wasRefused">Whether Azure DevOps refused a save with this token before.</param>
    public EditGroupForm(
        ActiveConnection connection, GroupState group, ITextClipboard clipboard, TimeProvider clock, bool wasRefused)
    {
        (_connection, _group, _clipboard, _clock) = (connection, group, clipboard, clock);
        _notice = wasRefused ? $"Azure DevOps refused a save with this token before. {EditVariableGroup.NeedsText}" : null;
        Show(group, GroupEdits.None);
    }

    /// <summary>The group's name as it was read.</summary>
    public string GroupName => _group.Name;

    [ObservableProperty]
    public partial string NameText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DescriptionText { get; set; } = string.Empty;

    /// <summary>The variables by name, then the new ones.</summary>
    [ObservableProperty]
    public partial ObservableCollection<EditGroupRow> Rows { get; private set; } = [];

    /// <summary>What the person changed so far.</summary>
    public GroupEdits Edits => new(
        NameText == _group.Name ? null : NameText,
        DescriptionText == _group.Description ? null : DescriptionText,
        [.. Rows.Select(r => r.Edit).OfType<VariableEdit>()]);

    // ---- The steps ----

    /// <summary>Whether somebody else's change is shown in place of the fields.</summary>
    public bool HasConflict => _theirs is not null;

    public bool IsEditing => IsChoosing && !HasConflict && _blocked is null;

    public bool IsShowingTheirs => IsChoosing && HasConflict;

    public override string ReviewText => HasConflict ? "Put mine on top of theirs" : "Review…";

    public override string? ChoicesTitle => HasConflict ? "Somebody else changed it" : _isSaved ? "Saved, but look at it" : null;

    public override string? ChoicesConsequence => _theirs is { } theirs
        ? (_wasUnanswered ? "Azure DevOps did not answer, and the group has changed since: your changes may be among these. " : string.Empty)
            + $"{_group.Name} was changed{(theirs.ChangedBy.Length > 0 ? $" by {theirs.ChangedBy}" : string.Empty)}{TimeOf(theirs)}, while you were editing.{(_wasUnanswered ? string.Empty : " Nothing was saved.")}"
        : null;

    public override string ReviewTitle => $"Change {_group.Name}?";

    public override string ReviewConsequence =>
        (Edits.Count == 0 ? "You want the group as it was before the save that was not answered. Save reads it first, and sends nothing if it is so."
            : Edits.Variables.Count == 0 ? $"Only its name or description changes{(_group.IsShared ? $", and only in this project. It is also used in {_group.OthersText}" : string.Empty)}."
            : $"Everyone who uses this group gets the new values{(_group.IsShared ? $", also in {_group.OthersText}" : string.Empty)}. A run that has started may not get them.")
        + (_group.IsShared ? " If another project uses it that is not named here, do not save." : string.Empty)
        + " Azure DevOps keeps no old values, so this cannot be undone."
        + (!GroupState.AreSecretsKept && Rows.Any(r => r.IsSecret && !r.IsRemoved) ? " With a secret in it, the group can then be changed only in the browser." : string.Empty);

    public override string Subject => _group.Name;

    public override string? ShownSubject => null;

    protected override string ConfirmWord => "Save";

    public override string? Warning => _asksToClose ? $"Esc again closes and drops {WordText.Count(Edits.Count, "change")}: nothing typed here is kept."
        : _notice ?? (_unanswered.Count > 0 && !HasConflict ? "Azure DevOps did not answer the last save: it may have been saved, or may still arrive. Save reads the group first." : null);

    public override string? Problem
    {
        get
        {
            if (_blocked is not null)
            {
                return _blocked;
            }

            if (HasConflict)
            {
                return Clashes.Count(c => c.IsMine is null) is > 0 and var open ? $"Choose for {(open == 1 ? "the one" : $"the {open.ToString(CultureInfo.InvariantCulture)}")} you both changed." : null;
            }

            return string.IsNullOrWhiteSpace(NameText) ? "Give the group a name."
                : Rows.Select(r => r.Error).OfType<string>().FirstOrDefault() ?? (Edits.Count == 0 && _unanswered.Count == 0 ? "Nothing is changed yet." : null);
        }
    }

    protected override string? ChoicesText => WordText.Count(Edits.Count, "change");

    /// <summary>The request, only in the review: until then the names may not make one.</summary>
    public override IReadOnlyList<WriteRequest> Requests => IsReviewing && Problem is null ? [EditVariableGroup.Shown(_connection, _group, Edits)] : [];

    public override void Review()
    {
        if (Problem is not null || IsReviewing)
        {
            return;
        }

        var isNothingLeft = false;
        if (_theirs is { } theirs)
        {
            var mine = Clashes.Where(c => c.TakesMine).Select(c => c.Clash.Key).ToHashSet(StringComparer.Ordinal);
            var (edits, _) = GroupEditRules.Rebase(Wishes, _group, theirs, mine.Contains, Sent);
            isNothingLeft = edits.Count == 0;
            (_theirs, _wasUnanswered, _notice) = (null, false, edits.Count == 0 ? "The group already has everything you changed, or theirs was chosen: nothing is left to save." : null);
            _group = theirs;
            Show(theirs, edits);
        }

        _asksToClose = false;
        if (Problem is null && !isNothingLeft)
        {
            _notice = null;
            ReviewRows = GroupEditRules.Review(_group, Edits);
            KeptText = GroupEditRules.KeptText(_group, Edits);
            MarksText = ReviewRows.Any(r => HasMarks(r.Old) || HasMarks(r.Now)) ? "· is a space at an end, ↵ a line break, ⇥ a tab." : null;
            CopyText = "Copy this list";
            base.Review();
        }

        Refresh();
    }

    private static bool HasMarks(string? text) => text is not null && text.AsSpan().IndexOfAny("·↵␍⇥") >= 0;

    // ---- The review ----

    [ObservableProperty]
    public partial IReadOnlyList<GroupDifference> ReviewRows { get; private set; } = [];

    /// <summary>What stays as it is.</summary>
    [ObservableProperty]
    public partial string KeptText { get; private set; } = string.Empty;

    /// <summary>What the marks in the values are; null without any.</summary>
    [ObservableProperty]
    public partial string? MarksText { get; private set; }

    [ObservableProperty]
    public partial string CopyText { get; private set; } = "Copy this list";

    /// <summary>Copies the review: Azure DevOps keeps no old values. No secret is in it.</summary>
    [RelayCommand]
    private async Task CopyReviewAsync() =>
        CopyText = await _clipboard.SetTextAsync(string.Join("\n\n", (IsShowingLeft ? LeftRows : ReviewRows).Select(r => r.ToCopy))) ? "Copied" : "The clipboard did not take it";

    // ---- Somebody else's change ----

    [ObservableProperty]
    public partial IReadOnlyList<GroupDifference> TheirChanges { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<GroupClashRow> Clashes { get; private set; } = [];

    public bool HasClashes => Clashes.Count > 0;

    /// <summary>When nothing of what differs is a name, a description or a variable.</summary>
    public string? OtherChangeText => HasConflict && TheirChanges.Count == 0 ? "The variables are the same: something else of the group was changed, or it was saved again." : null;

    /// <summary><c>2 changes, still here</c>.</summary>
    public string MineText => $"{WordText.Count(Wishes.Count, "change")}, still here";

    private void ShowTheirs(GroupRead now, bool wasUnanswered)
    {
        _ = now switch
        {
            GroupRead.Editable { Group: var theirs } => Conflict(theirs),
            GroupRead.BrowserOnly { Why: var why } => Stop(
                "It can only be changed in the browser now.", $"{(wasUnanswered ? "Azure DevOps did not answer, so your changes may have been saved." : "Nothing was saved.")} The group is not as it was. {why}"),
            GroupRead.Gone => Stop("The group is not there any more.", "Nothing more can be saved: the group was deleted, or you may not read it any more."),
        };
        Back();
        Refresh();

        bool Conflict(GroupState theirs)
        {
            _theirs = theirs;
            _wasUnanswered = wasUnanswered;
            _notice = null;
            TheirChanges = GroupEditRules.Between(_group, theirs, Edits);
            Clashes = [.. GroupEditRules.Rebase(Wishes, _group, theirs, _ => true, Sent).Clashes.Select(c => new GroupClashRow(c, Refresh))];
            return true;
        }

        bool Stop(string blocked, string notice)
        {
            End(blocked, notice, wasUnanswered ? "Your changes, which may be saved" : "Your changes, not saved", GroupEditRules.Review(_group, Edits));
            return true;
        }
    }

    // What was sent without an answer, and the edits with what was undone since: that may be there, so an undo is an edit back.
    private IReadOnlyList<GroupEdits> Sent => [.. _unanswered.Select(u => u.Edits)];

    private GroupEdits Wishes => UnansweredSave.WithUndone(Edits, _group, Sent);

    // ---- Nothing more can be saved here ----

    /// <summary>The changes that stay to be read and copied when nothing more can be saved here, and what they are.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GroupDifference> LeftRows { get; private set; } = [];

    [ObservableProperty]
    public partial string LeftTitle { get; private set; } = string.Empty;

    public bool IsShowingLeft => IsChoosing && _blocked is not null && LeftRows.Count > 0;

    private void End(string blocked, string notice, string title, IReadOnlyList<GroupDifference> rows)
    {
        (_blocked, _notice, LeftTitle, LeftRows, CopyText) = (blocked, notice, title, rows, "Copy this list");
    }

    private string TimeOf(GroupState group)
    {
        if (group.ChangedAt?.ToLocalTime() is not { } at)
        {
            return string.Empty;
        }

        return at.Date == _clock.GetUtcNow().ToLocalTime().Date
            ? $" at {at.ToString("HH:mm", CultureInfo.InvariantCulture)}"
            : $" on {at.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)}";
    }

    // ---- Saving ----

    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        _notice = null;
        var hasUnanswered = _unanswered.Count > 0;
        var before = hasUnanswered ? " The save before it, which was not answered, may have arrived." : string.Empty;
        System.Text.Json.Nodes.JsonObject? raw;
        try
        {
            raw = await EditVariableGroup.GetAsync(_connection, _group.Id, cancellationToken);
        }
        catch (AdoApiException ex)
        {
            Again($"Nothing was sent: the group could not be read right before. {ex.Message}{before}");
            throw new ActionNotSentException($"Nothing was sent: the variable group could not be read right before.{before}", ex);
        }

        var now = GroupState.Read(raw, _group.Id, GroupState.AreSecretsKept, _group.Projects);
        if (hasUnanswered && raw is not null && HasArrived(raw, now))
        {
            return;
        }

        if (now is not GroupRead.Editable { Group: var latest } || !latest.IsSameAs(_group))
        {
            AsksAgain = true;
            ShowTheirs(now, hasUnanswered);
            throw new ActionNotSentException(hasUnanswered
                ? "Nothing more was sent: the variable group has changed, and the save that was not answered may be among it."
                : "Nothing was saved: somebody else changed the variable group.");
        }

        var meant = EditVariableGroup.Meant(_connection, latest, Edits);
        var sent = new Unanswered(meant, Edits.WithoutSecrets(latest));
        var saved = await EditVariableGroup.SaveAsync(_connection, latest, Edits, ForgetSent, cancellationToken);
        Exception? failure = saved switch
        {
            GroupSaved.Done done => Done(done),
            GroupSaved.Unlike unlike => Unlike(unlike),
            GroupSaved.Refused refused => Refused(refused),
            GroupSaved.NotThere notThere => NoAnswer(notThere.Words, notThere.Error),
            GroupSaved.NotKnown notKnown => NoAnswer(notKnown.Words, notKnown.Error),
            GroupSaved.Changed changed => Changed(changed),
        };
        if (failure is not null)
        {
            throw failure;
        }

        Exception? Done(GroupSaved.Done done)
        {
            SuccessMessage = done.Words;
            return null;
        }

        // The dialog stays, for its list: it is the only record of the old values.
        Exception Unlike(GroupSaved.Unlike unlike)
        {
            AsksAgain = true;
            _isSaved = true;
            End("It is saved: nothing more is sent from here.", unlike.Words, "What you sent", ReviewRows);
            Back();
            Refresh();
            return new ActionFailedException(unlike.Words) { ReadAgain = true };
        }

        Exception Refused(GroupSaved.Refused refused)
        {
            Again(refused.Words + before);
            return new ActionFailedException("Azure DevOps refused to save the variable group.", refused.Error);
        }

        Exception NoAnswer(string words, AdoApiException error)
        {
            _unanswered.Add(sent);
            Again(words);
            return new ActionFailedException(words, error) { ReadAgain = true };
        }

        Exception Changed(GroupSaved.Changed changed)
        {
            _unanswered.Add(sent);
            AsksAgain = true;
            ShowTheirs(changed.Now, wasUnanswered: true);
            return new ActionFailedException("Azure DevOps did not answer, and the variable group has changed.", changed.Error) { ReadAgain = true };
        }
    }

    // A save without an answer is there after all: it is this person's own, not somebody else's change. True when that is all they
    // want by now; else what they want different from what was sent is shown as changes of it, what they undid too, and nothing more
    // is sent before they look at it.
    private bool HasArrived(System.Text.Json.Nodes.JsonObject raw, GroupRead now)
    {
        if (EditVariableGroup.IsThere(EditVariableGroup.Meant(_connection, _group, Edits), raw))
        {
            if (Edits.Count == 0)
            {
                Again("The group is as you want it, so nothing was sent. The save that Azure DevOps did not answer may still arrive.");
                throw new ActionNotSentException("Nothing was sent: the variable group is as you want it.");
            }

            SuccessMessage = "Saved the variable group. Azure DevOps did not answer the first time, but your changes are there; nothing was sent again."
                + EditVariableGroup.UnseenSecretText(Edits);
            return true;
        }

        if (_unanswered.Find(u => EditVariableGroup.IsThere(u.Meant, raw)) is not { } arrived)
        {
            return false;
        }

        // What is there is this person's own, so its secrets are too: they stop the edit here, not the telling of what is left.
        var there = now as GroupRead.Editable ?? GroupState.Read(raw, _group.Id, areSecretsKept: true, _group.Projects) as GroupRead.Editable;
        var (edits, lost) = there is null ? (Edits, []) : UnansweredSave.Onward(_group, Edits, arrived.Edits, there.Group, _connection.ProjectId);
        var lostText = lost.Count == 0 ? string.Empty : $" This cannot be carried over, and stays as it is there: {WordText.Join(lost)}.";
        _unanswered.Remove(arrived);
        AsksAgain = true;
        const string Arrived = "The save that Azure DevOps did not answer had arrived.";
        if (now is GroupRead.Editable { Group: var latest })
        {
            _group = latest;
            Show(latest, edits);
            _notice = $"{Arrived} This is the group with it. What you want different by now is listed as changes, also what you undid, and is not saved yet: look through it, and save again.{lostText}";
        }
        else
        {
            End(
                "It can only be changed in the browser now.",
                $"{Arrived} What you changed since is not saved.{lostText}{(now is GroupRead.BrowserOnly { Why: var why } ? " " + why : string.Empty)}",
                "Still to change, in the browser",
                GroupEditRules.Review(there?.Group ?? _group, edits));
        }

        Back();
        Refresh();
        throw new ActionNotSentException($"{Arrived} What you changed since is not saved yet.");
    }

    // The dialog opens again with why. In the review, unless something must be typed again first.
    private void Again(string why)
    {
        _notice = why;
        AsksAgain = true;
        if (Problem is not null)
        {
            Back();
        }

        Refresh();
    }

    private void ForgetSent()
    {
        foreach (var row in Rows)
        {
            row.ForgetSecret(wasSent: true);
        }

        Check();
    }

    /// <summary>The dialog is closed: nothing typed stays.</summary>
    public void Dispose()
    {
        foreach (var row in Rows)
        {
            row.ForgetSecret(wasSent: false);
        }

        _filling = true;
        Rows = [];
        ReviewRows = [];
        LeftRows = [];
        TheirChanges = [];
        Clashes = [];
        _theirs = null;
        _unanswered.Clear();
    }

    // ---- The fields ----

    [RelayCommand]
    private void AddVariable() => Add(isSecret: false);

    [RelayCommand]
    private void AddSecret() => Add(isSecret: true);

    /// <summary>Raised with a new row, for the view to put the keyboard in its name.</summary>
    public event EventHandler<EditGroupRow>? RowAdded;

    private EditGroupRow Add(bool isSecret, string name = "", string value = "")
    {
        var row = new EditGroupRow(this, null, new VariableEdit.Add(name, value, isSecret));
        Rows.Add(row);
        RowChanged();
        RowAdded?.Invoke(this, row);
        return row;
    }

    /// <summary>Raised after a new row went, with where it was, for the view to keep the keyboard there.</summary>
    public event EventHandler<int>? RowDropped;

    internal void Drop(EditGroupRow row)
    {
        var index = Rows.IndexOf(row);
        Rows.Remove(row);
        RowChanged();
        RowDropped?.Invoke(this, index);
    }

    /// <summary>Esc with something typed asks once, as nothing of it is kept.</summary>
    public override bool TakesEscape()
    {
        if (_asksToClose || Edits.Count == 0 || _blocked is not null)
        {
            return false;
        }

        _asksToClose = true;
        Refresh();
        return true;
    }

    partial void OnNameTextChanged(string value) => RowChanged();

    partial void OnDescriptionTextChanged(string value) => RowChanged();

    internal void RowChanged()
    {
        if (_filling)
        {
            return;
        }

        _asksToClose = false;
        Check();
        ChoicesChanged();
    }

    private void Check()
    {
        var twice = Rows.Where(r => !r.IsRemoved).GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Skip(1).Any()).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows)
        {
            row.Error = row.Check(twice);
            row.IsOldNameTaken = row.Original is { } old && old.Name != row.Name && Rows.Any(r => !ReferenceEquals(r, row) && !r.IsRemoved && r.Name == old.Name);
        }
    }

    private void Show(GroupState group, GroupEdits edits)
    {
        _filling = true;
        NameText = edits.Name ?? group.Name;
        DescriptionText = edits.Description ?? group.Description;
        var byName = edits.Variables.Where(e => e is not VariableEdit.Add).ToDictionary(e => e switch
        {
            VariableEdit.Change change => change.Name,
            VariableEdit.Remove remove => remove.Name,
            VariableEdit.Add add => add.Name,
        }, StringComparer.Ordinal);
        Rows =
        [
            .. group.Variables.Select(v => new EditGroupRow(this, v, byName.GetValueOrDefault(v.Name))),
            .. edits.Variables.OfType<VariableEdit.Add>().Select(a => new EditGroupRow(this, null, a)),
        ];
        Check();
        _filling = false;
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(HasConflict));
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(IsShowingTheirs));
        OnPropertyChanged(nameof(IsShowingLeft));
        OnPropertyChanged(nameof(HasClashes));
        OnPropertyChanged(nameof(OtherChangeText));
        OnPropertyChanged(nameof(MineText));
        ChoicesChanged();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsReviewing))
        {
            OnPropertyChanged(nameof(IsEditing));
            OnPropertyChanged(nameof(IsShowingTheirs));
            OnPropertyChanged(nameof(IsShowingLeft));
        }
    }

    // ---- --action ----

    private Task _looking = Task.CompletedTask;

    public override Task WhenCheckedAsync() => _looking;

    /// <summary>
    /// <c>set:&lt;variable&gt;=&lt;value&gt;</c>, <c>rename:&lt;variable&gt;=&lt;name&gt;</c>, <c>remove:</c>, <c>undo:</c> and
    /// <c>make-secret:&lt;variable&gt;</c>, <c>add:&lt;name&gt;=&lt;value&gt;</c>, <c>add-secret:&lt;name&gt;</c>, <c>group-name:</c>,
    /// <c>group-description:</c>, <c>review</c>, <c>back</c>, <c>use-theirs</c> and <c>use-mine</c> (the first not answered), and
    /// <c>look</c>, which reads the group as Save does right before it sends. None of them sends anything.
    /// </summary>
    public override bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        var (what, rest) = colon < 0 ? (name, string.Empty) : (name[..colon], name[(colon + 1)..]);
        var equals = rest.IndexOf('=', StringComparison.Ordinal);
        var (key, value) = equals < 0 ? (rest, string.Empty) : (rest[..equals], rest[(equals + 1)..].Replace("\\n", "\n", StringComparison.Ordinal));
        var row = Rows.FirstOrDefault(r => string.Equals(r.Name, key, StringComparison.OrdinalIgnoreCase));
        var clash = Clashes.FirstOrDefault(c => c.IsMine is null);
        switch (what)
        {
            case "set" when row is not null:
                row.Value = value;
                return true;
            case "rename" when row is not null:
                row.Name = value;
                return true;
            case "remove" when row is { IsRemoved: false }:
                row.RemoveOrUndo();
                if (row is { IsNew: false, IsRemoved: false })
                {
                    row.RemoveOrUndo();
                }

                return true;
            case "undo" when row is { ActionText: "Undo" }:
                row.RemoveOrUndo();
                return true;
            case "make-secret" when row is { CanMakeSecret: true }:
                row.MakeSecret();
                return true;
            case "add":
                Add(isSecret: false, key, value);
                return true;
            case "add-secret":
                // The value is invented here: a secret is never an argument, which other programs can read.
                Add(isSecret: true, key, "invented-secret");
                return true;
            case "group-name":
                NameText = rest;
                return true;
            case "group-description":
                DescriptionText = rest;
                return true;
            case "review" when Problem is null && !IsReviewing:
                Review();
                return IsReviewing;
            case "back" when IsReviewing:
                Back();
                return true;
            case "use-theirs" when clash is not null:
                clash.UseTheirs();
                return true;
            case "use-mine" when clash is not null:
                clash.UseMine();
                return true;
            case "look" when IsReviewing:
                _looking = LookAsync();
                return true;
            default:
                return base.Fill(name);
        }
    }

    private async Task LookAsync()
    {
        try
        {
            var now = await EditVariableGroup.ReadAsync(_connection, _group.Id, _group.Projects, CancellationToken.None);
            if (now is not GroupRead.Editable { Group: var latest } || !latest.IsSameAs(_group))
            {
                ShowTheirs(now, _unanswered.Count > 0);
            }
        }
        catch (AdoApiException ex)
        {
            _notice = $"The group could not be read. {ex.Message}";
            Refresh();
        }
    }
}
