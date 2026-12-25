using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The Edit dialog of one work item: its fields, then a review of what changed, checked by Azure DevOps before Save. It holds
/// the item it was opened for, so a selection that moves meanwhile changes nothing about what is saved where.
/// <para>
/// Only what differs from the item as read (<see cref="EditedItem"/>) is sent, behind a test of the revision read. When
/// someone changed the item since, nothing is saved: the form keeps the user's text, shows the other change, and only then
/// lets the user put theirs on top of the new revision.
/// </para>
/// </summary>
public sealed partial class EditWorkItemForm : ActionForm
{
    private readonly EditWorkItemContext _context;
    private readonly Func<Uri, Task<bool>> _openInBrowser;
    private readonly HashSet<string> _created = new(StringComparer.OrdinalIgnoreCase);
    private readonly EditMentions _mentions;
    private EditedItem _item;
    private EditedItem? _theirs;
    private IReadOnlyList<string> _tags = [];
    private string? _parentReason;
    private readonly HashSet<string> _taken = new(StringComparer.OrdinalIgnoreCase);
    private bool _showing;
    // The item itself was not found when a refusal made the form read it again: a 404 may also be about its new parent.
    private bool _isGone;

    /// <param name="context">What was read for it.</param>
    /// <param name="tags">A tag editor of its own, for the form's chips and picker.</param>
    /// <param name="seenTags">The tags the app has seen, offered when the project's cannot be read.</param>
    /// <param name="openInBrowser">Opens the item's page.</param>
    /// <param name="kept">What an earlier form of this item was closed with, or null.</param>
    /// <param name="writing">What the long texts suggest while they are typed; null: nothing.</param>
    public EditWorkItemForm(
        EditWorkItemContext context, TagEditor tags, Func<IEnumerable<string>> seenTags, Func<Uri, Task<bool>> openInBrowser, KeptEdit? kept = null,
        TextWriting? writing = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        Tags = tags ?? throw new ArgumentNullException(nameof(tags));
        SeenTags = seenTags ?? throw new ArgumentNullException(nameof(seenTags));
        _openInBrowser = openInBrowser ?? throw new ArgumentNullException(nameof(openInBrowser));
        _parentReason = context.ParentReason;
        foreach (var state in context.States)
        {
            States.Add(state);
        }

        foreach (var person in context.People)
        {
            People.Add(person);
        }

        foreach (var parent in context.Parents)
        {
            Parents.All.Add(parent);
        }

        var changes = kept?.Changes ?? new EditedChanges();
        writing = (writing ?? new TextWriting()) with { Chosen = kept?.People };
        Mentions = writing.People;
        Texts =
        [
            .. EditedItem.TextFields
                .Where(f => context.FieldNames.ContainsKey(f.Field) || changes.Texts.ContainsKey(f.Field))
                .Select(f => new EditedText(f.Field, context.FieldNames.GetValueOrDefault(f.Field) ?? f.Name, context.FieldNames.ContainsKey(f.Field), ImageTarget.ForWorkItem(context.Connection, Id, Name), FieldChanged, writing)),
        ];
        (Images, _mentions) = (new EditImages(Name, Texts), new EditMentions(Texts));
        _item = kept is not null && kept.Base.Rev != context.Item.Rev ? kept.Base : context.Item;
        Show(changes);
        Images.Take(kept?.Images);
        WasKept = kept is not null;
        if (!ReferenceEquals(_item, context.Item))
        {
            SetTheirs(context.Item);
        }
    }

    /// <summary>Told the item as Azure DevOps answered the save, before anything is reported.</summary>
    public Action<WorkItem>? Saved { get; init; }

    /// <summary>Names the people a text that is only shown mentions; null shows them as unknown.</summary>
    public IMarkdownMentions? Mentions { get; }

    public override MentionSession? Typing => _mentions.Typing;

    public int Id => _context.Item.Id;

    public string Name => _context.Item.Name;

    private Func<IEnumerable<string>> SeenTags { get; }

    // ---- The fields ----

    /// <summary>What was typed before the form was last closed is back.</summary>
    [ObservableProperty]
    public partial bool WasKept { get; private set; }

    [ObservableProperty]
    public partial string TitleText { get; set; } = string.Empty;

    public ObservableCollection<WorkItemState> States { get; } = [];

    // A picker may write null while its list changes: it reads as unchanged, here and for the two below.
    [ObservableProperty]
    public partial WorkItemState? ItemState { get; set; }

    public string? StatesNote => _context.StatesNote;

    public ObservableCollection<StoryPerson> People { get; } = [];

    [ObservableProperty]
    public partial StoryPerson? Assignee { get; set; }

    public SearchPickerItems<StoryParent> Parents { get; } = new(p => p.ToString());

    [ObservableProperty]
    public partial StoryParent? Parent { get; set; }

    /// <summary>Whether another parent can be chosen; a choice made before it could not stays, to be taken back.</summary>
    public bool CanChooseParent => _parentReason is null || Changes.Parent is not null;

    public string? ParentNote => _parentReason ?? _context.ParentNote;

    /// <summary>The tags' chips and picker; what is chosen is saved with the other fields.</summary>
    public TagEditor Tags { get; }

    /// <summary>The long texts the item's type has.</summary>
    public IReadOnlyList<EditedText> Texts { get; }

    /// <summary>The images added to them.</summary>
    public EditImages Images { get; }

    [ObservableProperty]
    public partial string? TitleError { get; private set; }

    [ObservableProperty]
    public partial string? AssigneeError { get; private set; }

    [ObservableProperty]
    public partial string? StateError { get; private set; }

    [ObservableProperty]
    public partial string? ParentError { get; private set; }

    [ObservableProperty]
    public partial string? TagsError { get; private set; }

    /// <summary>What was changed against the item as read: what would be sent, and what is kept when the form closes.</summary>
    public EditedChanges Changes => new EditedChanges(TitleText, ItemState?.Name, Assignee, Parent)
    {
        AddedTags = [.. _tags.Where(t => !TagNames.Contains(_item.Tags, t))],
        RemovedTags = [.. _item.Tags.Where(t => !TagNames.Contains(_tags, t))],
        NewTags = [.. _tags.Where(t => _created.Contains(t) && !TagNames.Contains(_item.Tags, t))],
        Texts = Texts.Where(t => t.Mine is not null).ToImmutableSortedDictionary(t => t.Field, t => t.Mine!),
        ConvertedFrom = Texts.Where(t => t.ConvertedFrom is not null).ToImmutableSortedDictionary(t => t.Field, t => t.ConvertedFrom!),
    }.Against(_item);

    /// <summary>What to keep when the form closes without saving.</summary>
    public KeptEdit Kept => new(_item, Images.WithAddresses(Changes)) { Images = Images.Kept, People = _mentions.Chosen };

    public bool HasChanges => Changes.Count > 0;

    // ---- Someone else changed it ----

    /// <summary>The item was changed since the form read it, and the user has not yet put their changes on the new revision.</summary>
    public bool HasConflict => _theirs is not null;

    public string? ConflictTitle => _theirs is null ? null : "Someone changed this item while you were writing. Your text is kept.";

    public string? ConflictDetail => _theirs is { } theirs ? OtherChange.InWords(theirs, _context.Me, IsOtherType, TheirChanges.Count) : null;

    /// <summary>Every field that differs, also those the form does not show.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<EditReviewRow> TheirChanges { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTheirsText), nameof(CanKeepMine))]
    public partial bool IsShowingTheirs { get; private set; }

    public string ShowTheirsText => IsShowingTheirs ? "Hide their change" : "Show their change";

    public bool HasTheirChanges => HasConflict && TheirChanges.Count > 0;

    // Seen, or there is nothing to see: only then can the user's changes go on top.
    private bool _sawTheirs;

    public bool CanKeepMine => HasConflict && !IsOtherType && (_sawTheirs || TheirChanges.Count == 0);

    // The form's fields, states and parents were read for one type.
    private bool IsOtherType => _theirs is { } theirs && !string.Equals(theirs.Type, _context.Item.Type, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    public void ToggleTheirs()
    {
        IsShowingTheirs = !IsShowingTheirs;
        _sawTheirs |= IsShowingTheirs;
        OnPropertyChanged(nameof(CanKeepMine));
    }

    /// <summary>
    /// The item as it is now takes the old one's place: fields the user did not change show the other person's values, the
    /// user's changes stay on top, and tags are added to and removed from theirs. Nothing is sent.
    /// </summary>
    [RelayCommand]
    public void KeepMine()
    {
        if (!CanKeepMine || _theirs is not { } theirs)
        {
            return;
        }

        Adopt(theirs, Changes.Against(theirs));
    }

    private void Adopt(EditedItem newest, EditedChanges mine)
    {
        _item = newest;
        _theirs = null;
        if (_context.ParentReason is null)
        {
            _parentReason = !newest.IsParentClear ? EditWorkItem.UnclearParentReason
                : newest.ParentId is { } id && Parents.All.All(p => p.Id != id) ? EditWorkItem.OtherParentReason
                : null;
        }

        IsShowingTheirs = false;
        TheirChanges = [];
        Show(mine);
        RequireDryRunAgain();
    }

    // The other person's value for one field both changed. It becomes what the field is compared with, so it is no change of
    // the user's, and typing on from it is an edit of theirs.
    private void UseTheirs(string field)
    {
        if (_theirs is not { } theirs)
        {
            return;
        }

        _item = _item.With(field, theirs);
        _taken.Add(field);
        _showing = true;
        try
        {
            switch (field)
            {
                case WorkItem.TitleField:
                    TitleText = _item.Title;
                    break;
                case WorkItem.StateField:
                    ItemState = StateOf(_item.State);
                    break;
                case WorkItem.AssignedToField:
                    Assignee = PersonOf(_item);
                    break;
                case WorkItem.ParentField:
                    Parent = ParentOf(_item);
                    break;
                case WorkItem.TagsField:
                    _tags = _item.Tags;
                    ShowTags();
                    break;
                default:
                    Texts.FirstOrDefault(t => string.Equals(t.Field, field, StringComparison.OrdinalIgnoreCase))?.Show(_item, null);
                    break;
            }
        }
        finally
        {
            _showing = false;
        }

        FieldChanged();
    }

    private void SetTheirs(EditedItem theirs)
    {
        _theirs = theirs;
        _sawTheirs = false;
        _taken.Clear();
        IsShowingTheirs = false;
        TheirChanges = [.. OtherChange.Between(_item, theirs, _context.FieldNames).Select(c => new EditReviewRow(c.Name, c.Before, c.After, _mentions.InNames(c)) { Field = c.Field })];
        MarkBoth();
        ConflictChanged();
        ChoicesChanged();
    }

    // Which of their changes the user changed too, on every change of a field; the rows stay, and so do the lines open in them.
    private void MarkBoth()
    {
        var mine = _theirs is null ? [] : Changes.Fields.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in TheirChanges)
        {
            var isBoth = mine.Contains(row.Field);
            row.WasMine |= isBoth;
            row.UseTheirs = isBoth ? row.UseTheirs ?? new RelayCommand(() => UseTheirs(row.Field)) : null;
            row.Note = isBoth ? Changes.NoteOver(_theirs!, row.Field)
                : _taken.Contains(row.Field) ? "The form has theirs now."
                : row.WasMine ? "You put it back as it was: theirs will be used." : null;
        }
    }

    private void ConflictChanged()
    {
        OnPropertyChanged(nameof(HasConflict));
        OnPropertyChanged(nameof(ConflictTitle));
        OnPropertyChanged(nameof(ConflictDetail));
        OnPropertyChanged(nameof(HasTheirChanges));
        OnPropertyChanged(nameof(CanKeepMine));
    }

    // ---- The dialog ----

    public override Task WhenCheckedAsync() => Task.WhenAll(base.WhenCheckedAsync(), Images.WhenAddedAsync(), _mentions.WhenLoadedAsync());

    public override string ReviewText => "Review…";

    public override string ReviewTitle => $"Save {Name}?";

    public override string ReviewConsequence => Images.InReview("Only what is listed is sent. It cannot be undone from the app. Azure DevOps may notify people.");

    public override string DryRunText => "Check (dry run)";

    protected override string ConfirmWord => "Save";

    protected override string PassedMessage => "Azure DevOps accepted it. Nothing is saved yet.";

    protected override string RefusedMessage => "Azure DevOps refused the check; nothing was saved.";

    protected override string UnansweredMessage => "Azure DevOps did not answer the check; nothing was saved.";

    protected override string? ChoicesText => Images.InFoot(Changes.Count);

    public override string Subject => $"{Name} · {_context.Connection.Project}";

    // The title already says the item.
    public override string? ShownSubject => null;

    // A removed item leaves every backlog and board.
    public override bool IsDestructive => Changes.State is { } state && CategoryOf(state) == WorkItemStateCategory.Removed;

    public override string? Problem
    {
        get
        {
            if (HasConflict)
            {
                return IsOtherType ? "Its type changed: cancel and choose Edit again. Your text is kept."
                    : CanKeepMine ? "Put your changes on the new version first."
                    : "Look at their change first.";
            }

            var changes = Changes;
            return Texts.FirstOrDefault(t => t.IsStranded) is { } stranded ? $"Your {stranded.Name} can no longer be saved here: copy it, then drop it."
                : string.IsNullOrWhiteSpace(TitleText) ? "Type a title."
                : changes.Title is { } title && title.Trim().Length > NewStoryRules.MaxTitle
                    ? $"The title is longer than {NewStoryRules.MaxTitle.ToString(CultureInfo.InvariantCulture)} characters."
                : changes.Assignee is { UniqueName: null } person && person != EditedChanges.Nobody
                    ? $"{person.Name} has no sign-in name, so nothing can be assigned to them here."
                : changes.Parent is not null && _parentReason is not null ? $"The parent cannot be changed here now: choose {ParentOf(_item)} again."
                : changes.Count == 0 ? "Nothing is changed yet."
                : Images.Problem;
        }
    }

    public override bool TakesEscape()
    {
        if (!Tags.IsPickerOpen)
        {
            return false;
        }

        Tags.Commit();
        return true;
    }

    /// <summary>The review: each changed field, old to new; a long text by its lines.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<EditReviewRow> ReviewRows { get; private set; } = [];

    private IReadOnlyList<JsonPatchOperation> Operations(EditedChanges changes) => changes.Operations(_item, _context.Connection.WorkItems.WorkItemUrl);

    public override IReadOnlyList<WriteRequest> Requests =>
    [
        .. Images.Requests,
        WriteRequest.Json(
            _context.Connection.Http,
            "PATCH",
            WorkItemsClient.WorkItemPath(Id),
            Operations(Images.AsShown(Changes)),
            AdoJsonContext.Default.IReadOnlyListJsonPatchOperation,
            WorkItemsClient.EditQuery(validateOnly: false),
            WorkItemsClient.CreateApiVersion,
            AdoHttp.JsonPatchMediaType),
    ];

    protected override async Task DryRunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _context.Connection.WorkItems.ValidateEditAsync(Id, Operations(Images.WithAddresses(Changes)), cancellationToken);
        }
        catch (AdoApiException ex)
        {
            if (await FindConflictAsync(ex, cancellationToken) || ShowErrors(ex))
            {
                // What to do is among the fields.
                Back();
            }

            throw;
        }
    }

    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        // What was shown and checked, with the images' addresses once they are uploaded.
        IReadOnlyList<JsonPatchOperation> operations;
        try
        {
            operations = Operations(await Images.UploadAsync(Changes, cancellationToken));
        }
        catch (ActionFailedException) when (Images.GoesOn())
        {
            AsksAgain = true;
            RequireDryRunAgain();
            Back();
            throw;
        }

        WorkItem? saved = null;
        try
        {
            saved = await _context.Connection.WorkItems.EditAsync(Id, operations, cancellationToken);
        }
        catch (AdoApiException ex) when (ex.WriteWasAccepted)
        {
            // Saved: only the answer could not be read, and the lists read it again.
        }
        catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
        {
            RequireDryRunAgain();
            if (await FindConflictAsync(ex, cancellationToken))
            {
                throw new ActionNotSentException($"Nothing was saved: someone changed {Name} meanwhile. Your text is kept.{Images.AfterFailure()}", ex);
            }

            if (_isGone || ex is { Kind: AdoErrorKind.NotFound, StatusCode: null })
            {
                throw new ActionFailedException(
                    $"Nothing was saved: {Name} was deleted, or the token cannot read it. What you typed is kept until the app closes, and Edit opens it again if the item is back.{Images.AfterFailure()}", ex);
            }

            ShowErrors(ex);
            throw new ActionFailedException($"Nothing was saved, and what you typed is kept: Edit opens it again. {ex.Message}{Images.AfterFailure()}", ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // No answer, a server error, or a cancel: it may be saved. Opening Edit again reads the item, which says.
            RequireDryRunAgain();
            throw new ActionFailedException(
                $"It is not known whether {Name} was saved. What you typed is kept: Edit reads the item again and shows what is not saved. {(ex is AdoApiException ? ex.Message : "No answer came back.")}{Images.AfterFailure()}", ex)
            {
                ReadAgain = true,
            };
        }

        SuccessMessage = $"Saved {Name}.";
        if (saved is not null)
        {
            Saved?.Invoke(saved);
        }
    }

    // Whether the refusal is because someone changed the item: asked of the item, not of the error's words or status.
    private async Task<bool> FindConflictAsync(AdoApiException refusal, CancellationToken cancellationToken)
    {
        _isGone = false;
        if (refusal.StatusCode is null)
        {
            return false;
        }

        try
        {
            var now = await EditWorkItem.ReadItemAsync(_context.Connection, Id, cancellationToken);
            if (now.Rev == _item.Rev)
            {
                return false;
            }

            if (now.ParentId is { } parent && Parents.All.All(p => p.Id != parent)
                && await EditWorkItem.ReadParentAsync(_context.Connection, parent, cancellationToken) is { } theirs)
            {
                Parents.All.Add(theirs);
            }

            SetTheirs(now);
            return true;
        }
        catch (Exception ex) when (ex is AdoApiException or ActionFailedException)
        {
            _isGone = ex is AdoApiException { Kind: AdoErrorKind.NotFound, StatusCode: null };

            // It cannot be read now: the refusal is said as it came, and nothing was saved.
            return false;
        }
    }

    // A rule's refusal at the field it names ("Rule Error for field Assigned To. …"); false when it names none shown here.
    private bool ShowErrors(AdoApiException refusal)
    {
        var field = EditWorkItem.RefusedField(refusal.ServerMessage, _context.FieldNames);
        switch (field)
        {
            case WorkItem.TitleField:
                TitleError = refusal.Message;
                return true;
            case WorkItem.AssignedToField:
                AssigneeError = refusal.Message;
                return true;
            case WorkItem.StateField:
                StateError = refusal.Message;
                return true;
            case WorkItem.ParentField:
                ParentError = refusal.Message;
                return true;
            case WorkItem.TagsField:
                TagsError = refusal.Message;
                return true;
            case not null when Texts.FirstOrDefault(t => string.Equals(t.Field, field, StringComparison.OrdinalIgnoreCase)) is { } text:
                text.Error = refusal.Message;
                return true;
            default:
                return false;
        }
    }

    // ---- Filling the fields ----

    /// <summary>Everything typed goes: the fields are the item's again.</summary>
    [RelayCommand]
    private void StartOver()
    {
        // From the newest read, when someone changed it since.
        if (!IsOtherType)
        {
            Adopt(_theirs ?? _item, new EditedChanges());
        }
    }

    // The item as read, with the user's changes in their place.
    private void Show(EditedChanges mine)
    {
        _showing = true;
        try
        {
            _created.Clear();
            _created.UnionWith(mine.NewTags);
            TitleText = mine.Title ?? _item.Title;
            StateOf(_item.State);
            ItemState = StateOf(mine.State ?? _item.State);
            Assignee = mine.Assignee is { } person ? Listed(person) : PersonOf(_item);
            if (mine.Parent is { } chosen && Parents.All.All(p => p.Id != chosen.Id))
            {
                Parents.All.Add(chosen);
            }

            var own = ParentOf(_item);
            Parent = mine.Parent is { } parent ? Parents.All.First(p => p.Id == parent.Id) : own;
            _tags = mine.TagsOn(_item);
            ShowTags();
            foreach (var text in Texts)
            {
                text.Show(_item, mine.Texts.GetValueOrDefault(text.Field), mine.ConvertedFrom.GetValueOrDefault(text.Field));
            }

            WasKept = false;
        }
        finally
        {
            _showing = false;
        }

        ConflictChanged();
        FieldChanged();
    }

    private WorkItemState StateOf(string name)
    {
        if (States.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) is { } listed)
        {
            return listed;
        }

        // A state the type no longer lists, or one of a list that could not be read.
        var state = new WorkItemState(name, WorkItemStateCategory.Unknown, null);
        States.Add(state);
        return state;
    }

    private WorkItemStateCategory CategoryOf(string state) =>
        States.FirstOrDefault(s => string.Equals(s.Name, state, StringComparison.OrdinalIgnoreCase))?.Category ?? WorkItemStateCategory.Unknown;

    private StoryPerson PersonOf(EditedItem item) => Listed(item.Assignee ?? EditedChanges.Nobody);

    private StoryPerson Listed(StoryPerson person)
    {
        var listed = People.FirstOrDefault(p => p.UniqueName is null ? p == person : string.Equals(p.UniqueName, person.UniqueName, StringComparison.OrdinalIgnoreCase));
        if (listed is null)
        {
            People.Add(person);
        }

        return listed ?? person;
    }

    private StoryParent ParentOf(EditedItem item)
    {
        var id = item.ParentId ?? 0;
        if (Parents.All.FirstOrDefault(p => p.Id == id) is { } listed)
        {
            return listed;
        }

        var unread = new StoryParent(id, "Work item", "cannot be read here");
        Parents.All.Add(unread);
        return unread;
    }

    private void ShowTags() => Tags.Show(TagTarget.ForForm($"edit:{Id.ToString(CultureInfo.InvariantCulture)}", Name, _tags, SeenTags, ChooseTags));

    private void ChooseTags(IReadOnlyList<string> tags, string? created)
    {
        if (created is not null)
        {
            _created.Add(created);
        }

        // A tag taken away and put back is written as it was.
        _tags = [.. tags.Select(t => _item.Tags.FirstOrDefault(own => TagNames.Same(own, t)) ?? t)];
        ShowTags();
        FieldChanged();
    }

    /// <summary>The item's page, for what cannot be changed here.</summary>
    [RelayCommand]
    private async Task OpenInBrowser()
    {
        var opened = false;
        try
        {
            opened = await _openInBrowser(OpenWorkItemInBrowser.Url(_context.Connection, Id));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Said below: the browser would not start.
        }

        BrowserNote = opened ? null : "The browser could not be opened.";
    }

    [ObservableProperty]
    public partial string? BrowserNote { get; private set; }

    /// <summary>
    /// Sets a field by name for <c>--action</c>: <c>title:</c>, <c>assignee:</c> (a name as listed), <c>state:</c>, <c>parent:</c>
    /// (an id, 0 for none), <c>add-tag:</c>, <c>remove-tag:</c>, <c>description:</c>, <c>acceptance:</c> (<c>\n</c> starts a new
    /// line), and <c>preview</c>, <c>review</c>, <c>show</c> (the first long text's lines), <c>back</c>, <c>show-theirs</c>,
    /// <c>use-theirs</c> (the first field both changed), <c>keep-mine</c>,
    /// <c>convert</c> (the first HTML text that can be asked for), and what <see cref="EditImages.Fill"/> takes.
    /// </summary>
    public override bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        switch (name)
        {
            case "review":
                Review();
                return IsReviewing;
            case "back":
                Back();
                return true;
            case "preview" when Texts.FirstOrDefault(t => t.CanType) is { } first:
                first.IsPreviewing = true;
                return true;
            case "convert" when Texts.FirstOrDefault(t => t.CanConvert) is { } html:
                html.Convert();
                return true;
            case "show" when ReviewRows.FirstOrDefault(r => r.HasLines) is { } row:
                row.IsOpen = true;
                return true;
            case "show-theirs" when HasConflict:
                ToggleTheirs();
                return true;
            case "use-theirs" when TheirChanges.FirstOrDefault(r => r.IsBoth) is { } both:
                both.UseTheirs!.Execute(null);
                return true;
            case "keep-mine" when CanKeepMine:
                KeepMine();
                return true;
        }

        var colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            return false;
        }

        var value = name[(colon + 1)..];
        switch (name[..colon])
        {
            case "title":
                TitleText = value;
                return true;
            case "assignee" when People.FirstOrDefault(p => string.Equals(p.Name, value, StringComparison.OrdinalIgnoreCase)) is { } person:
                Assignee = person;
                return true;
            case "state" when States.FirstOrDefault(s => string.Equals(s.Name, value, StringComparison.OrdinalIgnoreCase)) is { } state:
                ItemState = state;
                return true;
            case "parent" when CanChooseParent && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && Parents.All.FirstOrDefault(p => p.Id == id) is { } parent:
                Parent = parent;
                return true;
            case "add-tag" when TagNames.Problem(value) is null && !TagNames.Contains(_tags, value):
                ChooseTags([.. _tags, value], null);
                return true;
            case "remove-tag" when TagNames.Contains(_tags, value):
                ChooseTags([.. _tags.Where(t => !TagNames.Same(t, value))], null);
                return true;
            case "description":
                return _mentions.Write(WorkItem.DescriptionField, value);
            case "acceptance":
                return _mentions.Write(WorkItem.AcceptanceCriteriaField, value);
            default:
                return Images.Fill(name[..colon], value);
        }
    }

    partial void OnTitleTextChanged(string value) => FieldChanged();

    partial void OnItemStateChanged(WorkItemState? value) => FieldChanged();

    partial void OnAssigneeChanged(StoryPerson? value) => FieldChanged();

    partial void OnParentChanged(StoryParent? value) => FieldChanged();

    private void FieldChanged()
    {
        if (_showing)
        {
            return;
        }

        // A refusal was about the fields as they were.
        TitleError = AssigneeError = StateError = ParentError = TagsError = null;
        foreach (var text in Texts)
        {
            text.Error = null;
        }

        MarkBoth();
        OnPropertyChanged(nameof(CanChooseParent));
        OnPropertyChanged(nameof(ParentNote));
        ChoicesChanged();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The review is built as it opens: a text's lines are not compared on every key.
        if (e.PropertyName == nameof(IsReviewing) && IsReviewing)
        {
            ReviewRows = EditReview.Of(_item, Changes, CategoryOf, ParentOf(_item), Texts);
        }

        base.OnPropertyChanged(e);
    }
}
