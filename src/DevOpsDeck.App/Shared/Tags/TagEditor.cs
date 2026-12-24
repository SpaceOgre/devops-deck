using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Tags;

/// <summary>
/// What a tag picker changes: one pull request or work item, taken when the picker or a chip is made, so a selection
/// that moves afterwards changes nothing about where a tag goes.
/// </summary>
public sealed record TagTarget
{
    /// <summary>Which item it is (<c>pr:4821</c>): another key discards an open picker.</summary>
    public required string Key { get; init; }

    /// <summary>The item as words name it: <c>!4821</c>, <c>Task 4102</c>.</summary>
    public required string Words { get; init; }

    /// <summary><c>pull request</c> or <c>work item</c>.</summary>
    public required string Noun { get; init; }

    /// <summary>The item's tags now, in their order.</summary>
    public required IReadOnlyList<string> Tags { get; init; }

    /// <summary>The tags the app has seen elsewhere, offered when the project's list cannot be read.</summary>
    public Func<IEnumerable<string>> Seen { get; init; } = () => [];

    /// <summary>Whether <see cref="Tags"/> are not read yet (not empty): "+ Tag" shows, off.</summary>
    public bool TagsUnknown { get; init; }

    /// <summary>The merge queue's priority label, which Make priority and Remove priority own; null when there is none here.</summary>
    public string? PriorityLabel { get; init; }

    /// <summary>
    /// Told the tags as they were chosen, and the one of them no tag of the project has (else null), by a form that sends
    /// them later with its other fields: the editor then sends nothing itself. Null for a pane, whose <see cref="Add"/>, <see cref="Remove"/> and <see cref="Create"/> send at once.
    /// </summary>
    public Action<IReadOnlyList<string>, string?>? Choose { get; init; }

    /// <summary>The target of a form's tags (<see cref="Choose"/>).</summary>
    public static TagTarget ForForm(string key, string words, IReadOnlyList<string> tags, Func<IEnumerable<string>> seen, Action<IReadOnlyList<string>, string?> choose)
    {
        static ActionRequest Never(string tag) => throw new InvalidOperationException("A form's tags are sent by the form.");
        return new TagTarget { Key = key, Words = words, Noun = "work item", Tags = tags, Seen = seen, Choose = choose, Add = Never, Remove = Never, Create = Never };
    }

    /// <summary>The action that adds an existing tag (direct).</summary>
    public required Func<string, ActionRequest> Add { get; init; }

    /// <summary>The action that removes a tag (direct).</summary>
    public required Func<string, ActionRequest> Remove { get; init; }

    /// <summary>The action that creates a tag and adds it (asks first).</summary>
    public required Func<string, ActionRequest> Create { get; init; }
}

/// <summary>One of the item's tags, as a chip with its remove button.</summary>
public sealed record TagChip(string Name, bool CanRemove, IRelayCommand Remove)
{
    public string RemoveName => $"Remove the tag {Name}";

    public string ToolTip { get; init; } = string.Empty;
}

/// <summary>One tag of the picker's list.</summary>
public sealed partial class TagChoice(string name, string detail) : ObservableObject
{
    public string Name { get; } = name;

    public string Detail { get; } = detail;

    public string AccessibleName => $"Add the tag {Name}";

    [ObservableProperty]
    public partial bool IsTicked { get; set; }

    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }
}

/// <summary>
/// The tags of the item a detail pane shows: its chips, "+ Tag" and the picker. Typing filters the project's tags; Enter
/// or a click ticks. Only a close the user chose sends (<see cref="Commit"/>: Esc, a click outside the list, "+ Tag",
/// Create), each tag its own action with its own Undo; every other close discards. A name no tag has is offered as
/// "Create the tag", which asks first.
/// </summary>
public sealed partial class TagEditor : ObservableObject
{
    /// <summary>The most tags the list shows: typing narrows it.</summary>
    public const int MaxShown = 100;

    private readonly ActionPipeline _actions;
    private readonly Func<ActiveConnection> _connection;
    private readonly List<string> _ticked = [];
    private TagTarget? _target;
    private TagTarget? _picking;
    private IReadOnlyList<string>? _project;
    private bool _loading;
    private bool _committing;
    private string? _chipsOf;
    private string? _create;
    private int _highlight;

    public TagEditor(ActionPipeline actions, Func<ActiveConnection> connection)
    {
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    }

    [ObservableProperty]
    public partial IReadOnlyList<TagChip> Chips { get; private set; } = [];

    /// <summary>Whether the row shows: an item's tags are known and it has some, or takes some.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    /// <summary>Whether "+ Tag" shows: the item takes writes.</summary>
    [ObservableProperty]
    public partial bool CanEdit { get; private set; }

    /// <summary>Whether "+ Tag" is there: <see cref="CanEdit"/>, or off while the tags are not read yet.</summary>
    [ObservableProperty]
    public partial bool IsAddShown { get; private set; }

    [ObservableProperty]
    public partial string AddToolTip { get; private set; } = AddHint;

    private const string AddHint = "Add a tag (Shift+T)";

    /// <summary>Whether Shift+T opens the picker here: in a pane, not in a form's dialog, which takes no pane keys.</summary>
    [ObservableProperty]
    public partial bool HasShortcut { get; private set; } = true;

    /// <summary>What the create row says it does with a new tag.</summary>
    public string CreateNote => HasShortcut ? "asks first" : "created when you save";

    /// <summary>Why tags cannot change (a completed pull request), or null.</summary>
    public string? UnavailableReason { get; private set; }

    [ObservableProperty]
    public partial bool IsPickerOpen { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    public ObservableCollection<TagChoice> Choices { get; } = [];

    /// <summary>The create row's words, or null when it is not offered.</summary>
    [ObservableProperty]
    public partial string? CreateText { get; private set; }

    [ObservableProperty]
    public partial bool IsCreateHighlighted { get; private set; }

    /// <summary>What the list cannot show: it is being read, it could not be read, why a name is not offered.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>The tags ticked so far, in words, also those the filter hides.</summary>
    [ObservableProperty]
    public partial string? TickedText { get; private set; }

    [ObservableProperty]
    public partial bool HasNoChoices { get; private set; }

    /// <summary>The last batch sent (tests and screenshots wait for it).</summary>
    public Task Sending { get; private set; } = Task.CompletedTask;

    /// <summary>The last read of the project's tags.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Shows <paramref name="target"/>'s tags. Another item, or one that takes no writes any more, discards an open
    /// picker with nothing sent. The chips stay as they are while nothing about them changed, so a focused one keeps the
    /// focus through a refresh.
    /// </summary>
    public void Show(TagTarget? target, string? unavailableReason = null)
    {
        // Tags that are only unread for the moment (a push resets them) leave an open list as it is.
        var unread = target?.TagsUnknown == true && target.Key == _picking?.Key;
        if (_picking is not null && !unread && (target?.Key != _picking.Key || unavailableReason is not null))
        {
            Discard();
        }

        _target = target;
        UnavailableReason = unavailableReason;
        OnPropertyChanged(nameof(UnavailableReason));
        CanEdit = target is not null && unavailableReason is null;
        IsAddShown = CanEdit || target?.TagsUnknown == true;
        HasShortcut = target?.Choose is null;
        OnPropertyChanged(nameof(CreateNote));
        AddToolTip = !HasShortcut ? "Add a tag" : CanEdit ? AddHint : unavailableReason ?? AddHint;
        IsShown = target is not null && (IsAddShown || target.Tags.Count > 0);
        var chipsOf = target is null ? null : $"{target.Key}\n{CanEdit}\n{target.PriorityLabel}\n{string.Join('\n', target.Tags)}";
        if (chipsOf != _chipsOf)
        {
            _chipsOf = chipsOf;
            Chips = target is null ? [] : [.. target.Tags.Select(tag => Chip(target, tag))];
        }

        if (IsPickerOpen && target is { TagsUnknown: false })
        {
            _picking = target;
            Fill();
        }
    }

    /// <summary>
    /// The --action and palette names of a pane's tags, with a tag after the colon (<c>tags:exp</c> opens the picker with
    /// "exp" typed, through <paramref name="open"/>: what the pane does first is its own); null for any other name.
    /// </summary>
    public bool? StartAction(string name, Func<string?, bool> open)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(open);
        var parts = name.Split(':', 2);
        var argument = parts.Length == 2 ? parts[1] : null;
        return parts[0].ToLowerInvariant() switch
        {
            "tags" => open(argument),
            TagNames.AddAction => argument is not null && Add(argument),
            TagNames.RemoveAction => argument is not null && Remove(argument),
            TagNames.CreateAction => argument is not null && Create(argument),
            _ => null,
        };
    }

    /// <summary>Opens the picker (the button, Shift+T, the palette); false when the item takes no tags.</summary>
    public bool Open(string? query = null)
    {
        if (_target is not { } target || !CanEdit)
        {
            if (UnavailableReason is { } reason)
            {
                _actions.ReportFailure(reason);
            }

            return false;
        }

        _ticked.Clear();
        _picking = target;
        Query = query ?? string.Empty;
        _highlight = 0;
        IsPickerOpen = true;
        Loading = LoadAsync(target);
        return true;
    }

    /// <summary>Closes the list and sends what is ticked: only for a close the user chose.</summary>
    public void Commit()
    {
        _committing = true;
        IsPickerOpen = false;
        _committing = false;
    }

    /// <summary>Closes the list and sends nothing.</summary>
    public void Discard()
    {
        IsPickerOpen = false;
        _picking = null;
        _create = null;
        _ticked.Clear();
    }

    /// <summary>The pane is gone: nothing more is sent from here.</summary>
    public void Detach()
    {
        Discard();
        _target = null;
    }

    /// <summary>Up and Down in the box.</summary>
    public void Move(int delta)
    {
        var rows = Choices.Count + (CreateText is null ? 0 : 1);
        if (rows > 0)
        {
            _highlight = Math.Clamp(_highlight + delta, 0, rows - 1);
            Highlight();
        }
    }

    /// <summary>Enter in the box: ticks or unticks the highlighted tag, or starts creating the typed one.</summary>
    public void Activate()
    {
        if (_highlight < Choices.Count && _highlight >= 0)
        {
            var choice = Choices[_highlight];
            choice.IsTicked = !choice.IsTicked;
            Ticked(choice);
        }
        else if (CreateText is not null)
        {
            ChooseCreate();
        }
    }

    /// <summary>A row's tick changed.</summary>
    public void Ticked(TagChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        _ticked.RemoveAll(t => TagNames.Same(t, choice.Name));
        if (choice.IsTicked)
        {
            _ticked.Add(choice.Name);
        }

        ShowTicked();
    }

    /// <summary>The create row: closes the list, sends what is ticked, then asks about the new tag.</summary>
    [RelayCommand]
    public void ChooseCreate()
    {
        if (CreateText is not null)
        {
            _create = Query.Trim();
            Commit();
        }
    }

    /// <summary>
    /// Adds a tag by name to the item shown (<c>add-tag:Export</c>): at once when the project has it (or, with no list,
    /// the app has seen it), else the way of a new tag, which asks first. False when the name cannot be added.
    /// </summary>
    public bool Add(string tag)
    {
        if (!Applies(tag, out var target) || TagNames.Contains(target.Tags, tag))
        {
            return false;
        }

        Sending = AddAsync(target, tag.Trim());
        return true;
    }

    /// <summary>Removes one of the item's tags (the palette, <c>remove-tag:Backend</c>).</summary>
    public bool Remove(string tag)
    {
        if (!Applies(tag, out var target) || !TagNames.Contains(target.Tags, tag))
        {
            return false;
        }

        Sending = _actions.RunAsync(target.Remove(tag.Trim()).On(_connection()));
        return true;
    }

    /// <summary>Asks about creating a tag (<c>create-tag:exp</c>).</summary>
    public bool Create(string tag)
    {
        if (!Applies(tag, out var target))
        {
            return false;
        }

        Sending = _actions.RunAsync(target.Create(tag.Trim()).On(_connection()));
        return true;
    }

    /// <summary>F5: the project's tags are read again, now when the list is open, else when it next opens.</summary>
    public void Reread()
    {
        ProjectTags.Of(_connection()).Invalidate();
        _project = null;
        if (IsPickerOpen && _picking is { } target)
        {
            Loading = LoadAsync(target);
        }
    }

    public async Task WhenIdleAsync()
    {
        await Loading;
        await Sending;
    }

    // A name an action may carry, on an item that takes writes.
    private bool Applies(string tag, out TagTarget target)
    {
        target = _target!;
        return CanEdit && _target is not null && TagNames.Problem(tag) is null && !IsPriority(target, tag);
    }

    private async Task AddAsync(TagTarget asked, string tag)
    {
        var known = await ProjectTags.Of(_connection()).GetRecentAsync() ?? [.. asked.Seen()];

        // The read took time: still the same item, still taking writes, still without the tag.
        if (_target is not { } target || target.Key != asked.Key || !CanEdit || TagNames.Contains(target.Tags, tag))
        {
            return;
        }

        var existing = known.FirstOrDefault(t => TagNames.Same(t, tag));
        await _actions.RunAsync((existing is null ? target.Create(tag) : target.Add(existing)).On(_connection()));
    }

    private static bool IsPriority(TagTarget target, string tag) => target.PriorityLabel is { } label && TagNames.Same(label, tag);

    private TagChip Chip(TagTarget target, string tag)
    {
        var priority = IsPriority(target, tag);
        var removable = CanEdit && !priority;
        // The chips outlive a refresh, so a press takes the item as it is then (the same key, or the chips were rebuilt).
        return new TagChip(tag, removable, new RelayCommand(() =>
        {
            if (CanEdit && _target is { } now)
            {
                if (now.Choose is { } choose)
                {
                    choose([.. now.Tags.Where(t => !TagNames.Same(t, tag))], null);
                    return;
                }

                Sending = _actions.RunAsync(now.Remove(tag).On(_connection()));
            }
        }))
        {
            ToolTip = priority ? $"{tag}: the merge queue's priority label. Make priority and Remove priority change it." : $"Tag: {tag}",
        };
    }

    partial void OnQueryChanged(string value)
    {
        if (IsPickerOpen)
        {
            _highlight = 0;
            Fill();
        }
    }

    partial void OnIsPickerOpenChanged(bool value)
    {
        if (value)
        {
            return;
        }

        var target = _picking;
        var ticked = _ticked.ToList();
        var create = _create;
        _picking = null;
        _create = null;
        _ticked.Clear();
        // Any close that nobody asked for sends nothing.
        if (!_committing || target is null)
        {
            return;
        }

        if (target.Choose is { } choose)
        {
            string[] added = [.. ticked, .. create is null ? Array.Empty<string>() : [create]];
            if (added.Length > 0)
            {
                choose([.. target.Tags, .. added.Where(t => !TagNames.Contains(target.Tags, t))], create);
            }

            return;
        }

        if (ticked.Count > 0 || create is not null)
        {
            Sending = SendAsync(target, ticked, create);
        }
    }

    // After the list is gone and the keys are back where they were, so a create's dialog gets them. A ticked tag the
    // project no longer has (the list was old, or only tags seen in the app were offered) goes the create way, which asks.
    private async Task SendAsync(TagTarget target, IReadOnlyList<string> ticked, string? create)
    {
        var era = _actions.Era;
        await Task.Yield();
        var known = ticked.Count > 0 ? await ProjectTags.Of(_connection()).GetRecentAsync() : null;
        if (era != _actions.Era)
        {
            _actions.ReportFailure("The connection or profile changed: the tags are not sent.");
            return;
        }

        List<(string Name, ActionRequest Action)> requests = [];
        foreach (var tag in ticked)
        {
            // With no list at all there is nothing to check against: sent as ticked.
            var existing = known?.FirstOrDefault(t => TagNames.Same(t, tag));
            requests.Add((tag, known is null ? target.Add(tag) : existing is null ? target.Create(tag) : target.Add(existing)));
        }

        if (create is not null)
        {
            requests.Add((create, target.Create(create)));
        }

        await _actions.RunEachAsync([.. requests.Select(r => (r.Name, r.Action.On(_connection())))]);
    }

    private async Task LoadAsync(TagTarget target)
    {
        var tags = ProjectTags.Of(_connection());
        var read = tags.GetAsync();
        _loading = !read.IsCompleted;
        _project = null;
        Fill();
        var names = await read;
        // Only for the picker that asked: it may be closed, or open on another item, by now.
        if (!IsPickerOpen || _picking?.Key != target.Key)
        {
            return;
        }

        _loading = false;
        _project = names;
        Fill();
    }

    private void Fill()
    {
        if (_picking is not { } target)
        {
            return;
        }

        var failure = _loading ? null : ProjectTags.Of(_connection()).Failure;
        var known = _project ?? (_loading ? [] : [.. target.Seen()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)]);
        var detail = _project is null ? "seen in the app" : "used in this project";
        var typed = Query.Trim();
        var matches = known
            .Where(t => !TagNames.Contains(target.Tags, t) && !IsPriority(target, t))
            .Where(t => t.Contains(typed, StringComparison.CurrentCultureIgnoreCase))
            // The tag typed in full comes first, so Enter takes it rather than a longer one.
            .OrderByDescending(t => TagNames.Same(t, typed))
            .ThenByDescending(t => t.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
        Choices.Clear();
        foreach (var name in matches.Take(MaxShown))
        {
            Choices.Add(new TagChoice(name, detail) { IsTicked = TagNames.Contains(_ticked, name) });
        }

        var problem = typed.Length == 0 ? null : TagNames.Problem(typed);
        var exists = TagNames.Contains(known, typed) || TagNames.Contains(target.Tags, typed);
        // A new name is offered only against the project's list: without it, another spelling could be made unseen.
        var create = typed.Length > 0 && problem is null && !exists && !IsPriority(target, typed) && _project is not null;
        CreateText = create ? $"Create the tag “{typed}”…" : null;
        HasNoChoices = !_loading && Choices.Count == 0 && !create;
        var notes = new List<string>(3);
        if (_loading)
        {
            notes.Add("Reading the project's tags…");
        }

        if (failure is not null)
        {
            notes.Add($"The project's tags could not be read, so these are the ones seen in the app and no new tag can be created. F5 tries again. {failure}");
        }

        if (problem is not null)
        {
            notes.Add(problem);
        }
        else if (typed.Length > 0 && IsPriority(target, typed))
        {
            notes.Add($"“{target.PriorityLabel}” is the merge queue's priority label: use Make priority or Remove priority.");
        }
        else if (typed.Length > 0 && TagNames.Contains(target.Tags, typed))
        {
            notes.Add($"{target.Words} has that tag already.");
        }

        if (matches.Count > MaxShown)
        {
            notes.Add("More tags than are shown: type to narrow the list.");
        }

        Note = notes.Count == 0 ? null : string.Join(" ", notes);
        _highlight = Math.Clamp(_highlight, 0, Math.Max(0, Choices.Count + (create ? 1 : 0) - 1));
        Highlight();
        ShowTicked();
    }

    private void Highlight()
    {
        for (var i = 0; i < Choices.Count; i++)
        {
            Choices[i].IsHighlighted = i == _highlight;
        }

        IsCreateHighlighted = CreateText is not null && _highlight == Choices.Count;
    }

    private void ShowTicked() =>
        TickedText = _ticked.Count == 0 ? null : $"Adds on closing: {string.Join(", ", _ticked)}";
}
