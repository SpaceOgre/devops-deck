using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What a work item row shows besides its own facts.</summary>
public enum WorkItemRowStyle
{
    /// <summary>My work items (home): no progress. The assignee shows as on the Sprints page.</summary>
    Mine,

    /// <summary>The team's (the Sprints page): a story's progress.</summary>
    Team,
}

/// <summary>
/// One work item row: part of the slice's public contract, shown by the home page and the Sprints page. Updated in place by the list
/// differ (<see cref="Update"/>), so selection survives a refresh.
/// </summary>
public sealed partial class WorkItemRowViewModel(int id, Guid? project = null) : FetchedRow, IPaneSubject
{
    public int Id { get; } = id;

    /// <summary>
    /// What the detail pane read for this row while it was selected (its texts, children and discussion), kept until a
    /// refresh brings another revision of it, so selecting it again reads nothing.
    /// </summary>
    public WorkItemPaneData? PaneData { get; set; }

    /// <summary>Whether the pane shows its long description whole.</summary>
    public bool IsDescriptionOpen { get; set; }

    /// <summary>The id as text, shown in a monospace font.</summary>
    public string IdText { get; } = id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The data the row shows; actions read it.</summary>
    [ObservableProperty]
    public partial WorkItemSnapshot? Snapshot { get; private set; }

    /// <summary>The states the item's type allows, in workflow order (empty until known).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<WorkItemState> States { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStoryHeader), nameof(IsChild))]
    public partial WorkItemRowKind Kind { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Type { get; private set; } = string.Empty;

    /// <summary>The type's icon in <c>Icons.axaml</c>.</summary>
    [ObservableProperty]
    public partial string IconKey { get; private set; } = KindIcons.WorkItem;

    /// <summary>The type's colour from Azure DevOps; null when it gave none (then the icon is neutral).</summary>
    [ObservableProperty]
    public partial HexColour? TypeColour { get; private set; }

    [ObservableProperty]
    public partial string State { get; private set; } = string.Empty;

    /// <summary>The state's colour from Azure DevOps; null when it gave none (then <see cref="StateStatus"/> shows).</summary>
    [ObservableProperty]
    public partial HexColour? StateColour { get; private set; }

    /// <summary>The state category's status colour, the fallback for <see cref="StateColour"/>.</summary>
    [ObservableProperty]
    public partial StatusKind StateStatus { get; private set; }

    /// <summary>
    /// The row's secondary text: who it is assigned to, or <c>Unassigned</c>, on every row of home and the Sprints page
    /// alike (home's rows hid it when it was me and read emptier).
    /// </summary>
    [ObservableProperty]
    public partial string Metadata { get; private set; } = string.Empty;

    /// <summary>
    /// On a story shown in a sprint other than its own, for its tasks and bugs there: <c>Story in Sprint 23</c> (or
    /// <c>Story in the backlog</c> when its iteration is none of the team's sprints), on line 2
    /// (it gives way first; the tooltip says it too); else empty. Such a row's title is greyed (the view's <c>muted</c>
    /// class on <see cref="IsMuted"/>), as Azure DevOps greys a parent shown for its children in another sprint.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSprintNote), nameof(IsMuted))]
    public partial string SprintNote { get; private set; } = string.Empty;

    public bool HasSprintNote => SprintNote.Length > 0;

    public override bool IsMuted => HasSprintNote || IsKept;

    /// <summary>
    /// On a row of the Backlog view's backlog group in an iteration other than the backlog iteration itself: where it is
    /// (<c>In Mobile team\Sprint 7</c>, <see cref="Sprints.BacklogRules.IterationNote"/>), on line 2; else empty.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIterationNote))]
    public partial string IterationNote { get; private set; } = string.Empty;

    public bool HasIterationNote => IterationNote.Length > 0;

    /// <summary>How long ago it last changed: <c>2h</c>, <c>3d</c>.</summary>
    [ObservableProperty]
    public partial string Age { get; private set; } = string.Empty;

    /// <summary>The row's tooltip: type, id and full title.</summary>
    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string AssignedTo { get; private set; } = string.Empty;

    /// <summary>The assignee, for their avatar; null when unassigned.</summary>
    [ObservableProperty]
    public partial PersonKey? AssignedToPerson { get; private set; }

    /// <summary>Whether the row shows the assignee's avatar (anyone assigned; not for Unassigned).</summary>
    [ObservableProperty]
    public partial bool ShowsAssignee { get; private set; }

    /// <summary>
    /// Its own sprint, from its iteration (<see cref="WorkItemRules.SprintLine"/>): <c>Sprint 23 · test · 5 days left</c>,
    /// a sprint's plain name, or <c>Backlog (no sprint)</c>; never the group it is listed in.
    /// </summary>
    [ObservableProperty]
    public partial string Sprint { get; private set; } = string.Empty;

    /// <summary>
    /// For a story listed outside its own sprint: <c>Listed here for its tasks and bugs in Sprint 24.</c>, a muted line under
    /// the pane's Sprint line; else empty.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSprintListedNote))]
    public partial string SprintListedNote { get; private set; } = string.Empty;

    public bool HasSprintListedNote => SprintListedNote.Length > 0;

    /// <summary>The parent in words (<c>User Story 4100 · Checkout flow</c>), or empty.</summary>
    [ObservableProperty]
    public partial string Parent { get; private set; } = string.Empty;

    /// <summary>The parent's type icon, when the parent was read.</summary>
    [ObservableProperty]
    public partial string? ParentIconKey { get; private set; }

    /// <summary>The parent's type colour, as <see cref="TypeColour"/>.</summary>
    [ObservableProperty]
    public partial HexColour? ParentTypeColour { get; private set; }

    /// <summary>The parent as the list holds it; null when it does not.</summary>
    public WorkItemSnapshot? ParentSnapshot { get; private set; }

    /// <summary>The parent as people write it: <c>User Story 4100</c> when read, else its id.</summary>
    [ObservableProperty]
    public partial string ParentLabel { get; private set; } = string.Empty;

    /// <summary>The parent's title when read, else empty.</summary>
    [ObservableProperty]
    public partial string ParentTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Description { get; private set; } = string.Empty;

    /// <summary>A story's progress on the Sprints page (<c>3/5 done</c>); empty elsewhere and on other rows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    public partial string Progress { get; private set; } = string.Empty;

    /// <summary>The progress's compact form for a narrow row: the counts alone (<c>3/5</c>).</summary>
    [ObservableProperty]
    public partial string ProgressCompact { get; private set; } = string.Empty;

    /// <summary>The progress in words, for its tooltip.</summary>
    [ObservableProperty]
    public partial string ProgressToolTip { get; private set; } = string.Empty;

    public bool HasProgress => Progress.Length > 0;

    /// <summary>
    /// The environments its fields say it reached (<see cref="WorkItemEnvironmentFields"/>), as badges in promotion order,
    /// with their compact form; none without the profile's fields or their values.
    /// </summary>
    [ObservableProperty]
    public partial EnvironmentBadges Environments { get; private set; } = EnvironmentBadges.None;

    public bool IsStoryHeader => Kind == WorkItemRowKind.Story;

    public bool IsChild => Kind == WorkItemRowKind.Child;

    /// <summary>
    /// Whether the row has the Backlog view's fold column (a story's chevron, or room under it for a task or bug): false on
    /// home and in the Sprints view, whose rows stay as they were.
    /// </summary>
    [ObservableProperty]
    public partial bool HasFoldColumn { get; private set; }

    /// <summary>A story with tasks or bugs to show or hide: the chevron.</summary>
    [ObservableProperty]
    public partial bool CanFold { get; private set; }

    /// <summary>Whether the story's tasks and bugs are shown under it.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>Open while the filter matched a task or bug under it (or, Mine, it is listed only for one of mine): the chevron is off.</summary>
    [ObservableProperty]
    public partial bool IsFoldForced { get; private set; }

    /// <summary>The chevron's name and tooltip: <c>Show the tasks and bugs of User Story 4160</c>.</summary>
    [ObservableProperty]
    public partial string FoldText { get; private set; } = string.Empty;

    /// <summary>
    /// The Backlog view's fold state for this row (<see cref="Sprints.BacklogRow"/>); <paramref name="toggle"/> opens or
    /// closes the story (the chevron's click).
    /// </summary>
    public void SetFold(bool canFold, bool isOpen, bool isForced, Action<WorkItemRowViewModel>? toggle)
    {
        _toggle = toggle;
        HasFoldColumn = true;
        CanFold = canFold;
        IsOpen = isOpen;
        IsFoldForced = isForced;
        FoldText = !canFold ? string.Empty
            : isForced ? $"The items under {Name} stay shown while the filter or Mine lists one of them."
            : isOpen ? $"Hide the items under {Name}"
            : $"Show the items under {Name}";
    }

    /// <summary>Opens or closes the story (the chevron).</summary>
    [RelayCommand]
    public void ToggleFold() => _toggle?.Invoke(this);

    private Action<WorkItemRowViewModel>? _toggle;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    public bool HasParent => Parent.Length > 0;

    /// <summary>The type and id: <c>Task 4211</c>.</summary>
    public string Name => $"{Type} {IdText}";

    Shared.Items.ItemRef IPaneSubject.Ref => WorkItemItemTab.RefOf(Id, project);

    string IPaneSubject.SubjectName => Name;

    string IPaneSubject.ShortLabel => IdText;

    string? IPaneSubject.Title => Title;

    string IPaneSubject.IconKey => IconKey;

    HexColour? IPaneSubject.IconColour => TypeColour;

    StatusKind IPaneSubject.Status => StateStatus;

    public void Update(WorkItemEntry entry, SprintInPhase sprint, WorkItemList list, DateTimeOffset now) =>
        Update(entry, sprint, list, now, WorkItemRowStyle.Mine);

    public void Update(WorkItemEntry entry, SprintInPhase sprint, WorkItemList list, DateTimeOffset now, WorkItemRowStyle style)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(sprint);
        ArgumentNullException.ThrowIfNull(list);
        Show(entry, entry.SprintLine ?? WorkItemRules.SprintLine(entry.Item.IterationPath, [sprint], list.Sprints), list, now, style);
        SprintListedNote = entry.StorySprint is null ? string.Empty : $"Listed here for the items under it in {sprint.Sprint.Name}.";
    }

    /// <summary>
    /// Shows a row of a list that is not grouped by relevant sprint (the Backlog view): its own sprint as
    /// <paramref name="sprintLine"/> (<see cref="WorkItemRules.SprintLine"/>), the rest as <see cref="Update(WorkItemEntry, SprintInPhase, WorkItemList, DateTimeOffset, WorkItemRowStyle)"/>,
    /// and <paramref name="iterationNote"/> (where it is, when that is not plain) as <see cref="IterationNote"/>.
    /// </summary>
    public void UpdateListed(WorkItemEntry entry, string sprintLine, WorkItemList list, DateTimeOffset now, WorkItemRowStyle style, string? iterationNote = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(sprintLine);
        ArgumentNullException.ThrowIfNull(list);
        Show(entry, sprintLine, list, now, style);
        SprintListedNote = string.Empty;
        IterationNote = iterationNote ?? string.Empty;
    }

    /// <summary>
    /// Shows one work item read on its own (a tab beside the selection): its type's states and colour from
    /// <paramref name="type"/>; its sprint as <paramref name="sprint"/> (the sprint and phase, when a running list knows
    /// the sprint), else the last part of its iteration path; and its parent as <paramref name="parent"/> (type, id and
    /// title) when it was read, else by id only.
    /// </summary>
    public void UpdateAlone(
        WorkItemSnapshot item,
        WorkItemTypeStates? type,
        DateTimeOffset now,
        string? sprint = null,
        WorkItemSnapshot? parent = null,
        WorkItemTypeStates? parentType = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        sprint ??= WorkItemRules.SprintLine(item.IterationPath, [], []);
        IReadOnlyList<WorkItemTypeStates> types = [.. new[] { type, parentType }.OfType<WorkItemTypeStates>()];
        SprintListedNote = string.Empty;
        Show(
            new WorkItemEntry(item, WorkItemRowKind.Standalone),
            sprint,
            new WorkItemList([], [item], parent is null ? [] : [parent], types),
            now,
            WorkItemRowStyle.Mine);

        // An item without a type of its own (another project's) takes none from a parent whose type has the same name.
        if (type is null)
        {
            TypeColour = null;
            States = [];
            StateColour = null;
            StateStatus = WorkItemRules.Status(WorkItemRules.CategoryOf(States, item.State));
        }
    }

    private void Show(WorkItemEntry entry, string sprint, WorkItemList list, DateTimeOffset now, WorkItemRowStyle style)
    {
        var item = entry.Item;
        Snapshot = item;
        IterationNote = string.Empty;
        Kind = entry.Kind;
        Title = item.Title;
        Type = item.Type;
        IconKey = WorkItemRules.IconKey(item.Type);
        TypeColour = WorkItemRules.TypeColourOf(list, item.Type);
        States = WorkItemRules.StatesOf(list, item.Type);
        State = item.State;
        StateColour = WorkItemRules.ColourOf(States, item.State);
        StateStatus = WorkItemRules.Status(WorkItemRules.CategoryOf(States, item.State));
        AssignedTo = item.AssignedTo ?? "Unassigned";
        Metadata = AssignedTo;
        AssignedToPerson = item.AssignedTo is { } name ? PersonKey.Of(item.AssignedToId, name, descriptor: item.AssignedToDescriptor) : null;
        ShowsAssignee = AssignedToPerson is not null;
        var progress = style == WorkItemRowStyle.Team && entry.Kind == WorkItemRowKind.Story ? WorkItemRules.Progress(list, item.Id) : null;
        Progress = progress?.Text ?? string.Empty;
        ProgressCompact = progress?.Compact ?? string.Empty;
        ProgressToolTip = progress?.Description ?? string.Empty;
        Age = TimeText.Age(item.ChangedAt, now);
        Environments = WorkItemEnvironmentFields.Badges(item);
        SprintNote = entry.StorySprint is { } own ? $"{entry.Item.Type} in {own}" : string.Empty;
        var tip = Environments.Any ? $"{item.Name}: {item.Title}{System.Environment.NewLine}{Environments.ToolTip}" : $"{item.Name}: {item.Title}";
        ToolTip = entry.StorySprint is { } storySprint
            ? $"{tip}{System.Environment.NewLine}It is in {storySprint}, and heads the items under it in this sprint too."
            : tip;
        Sprint = sprint;
        var parent = item.ParentId is { } parentId
            ? list.Items.Concat(list.Parents).FirstOrDefault(p => p.Id == parentId)
            : null;
        Parent = parent is not null
            ? $"{parent.Name} · {parent.Title}"
            : item.ParentId is { } id ? id.ToString(CultureInfo.InvariantCulture) : string.Empty;
        ParentIconKey = parent is null ? null : WorkItemRules.IconKey(parent.Type);
        // A parent in another project (its project is not the item's) gets no colour of this one.
        ParentTypeColour = parent is null || (parent.Project is { } theirs && item.Project is { } ours && !string.Equals(theirs, ours, StringComparison.OrdinalIgnoreCase))
            ? null
            : WorkItemRules.TypeColourOf(list, parent.Type);
        ParentLabel = parent?.Name ?? (item.ParentId is { } parentLabelId ? parentLabelId.ToString(CultureInfo.InvariantCulture) : string.Empty);
        ParentTitle = parent?.Title ?? string.Empty;
        ParentSnapshot = parent;
        Description = item.Description;
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(HasParent));
        OnPropertyChanged(nameof(Name));
    }
}
