using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>Why the pane's variables are shown again, which decides where the cursor goes.</summary>
internal enum VariablesChange
{
    /// <summary>Another group: the first variable the filter finds, else none.</summary>
    Group,

    /// <summary>Another filter: the first one found, unless the cursor is on one that is.</summary>
    Filter,

    /// <summary>The same group read again: where it was, also when the filter does not find it.</summary>
    Refresh,
}

/// <summary>
/// The selected variable group: who changed it, and its variables as a table with a cursor (j/k, or a click), whose value
/// Enter and Ctrl+C copy. It reads nothing of its own: the list came with everything, and only Edit reads the group again.
/// </summary>
public sealed partial class LibraryDetailViewModel : ObservableObject, IDisposable
{
    /// <summary><c>--action select-variable:Log.Level</c>: puts the cursor on that variable.</summary>
    public const string SelectVariableAction = "select-variable:";

    private readonly LibraryPanel _panel;
    private readonly PaneFocus _panes;
    private readonly BoundActions<LibraryGroup> _bound;
    private readonly Dictionary<string, LibraryVariableRow> _rows = new(StringComparer.Ordinal);
    private LibraryVariableRow? _copied;
    private bool _isShowing;

    public LibraryDetailViewModel(LibraryPanel panel, AppServices services, PaneFocus panes, Func<IReadOnlyList<LibraryRowViewModel>> rows)
    {
        _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        _panes = panes ?? throw new ArgumentNullException(nameof(panes));
        ArgumentNullException.ThrowIfNull(services);
        Selection = new RowSelection<LibraryRowViewModel>(rows, row => row.Id) { GoneReason = RowSelection.NoLongerListed };
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;
        Links = new LinkCursor(CopyValueAsync, OpenGroupAsync) { Noun = "variable" };
        Links.PropertyChanged += OnCursorChanged;
        var (clipboard, launcher, connection) = (services.Clipboard, services.Launcher, panel.Connection);
        _bound = new BoundActions<LibraryGroup>(services.Actions, () => Selected?.Group, Selection.Claim, () => connection);
        Editing = new GroupEditing(panel, services);
        EditAction = _bound.Add(LibraryActions.Edit, EditVariableGroup.Check, Editing.RunAsync);
        CopyValueAction = _bound.Add(LibraryActions.CopyValue, _ => LibraryActions.CheckValue(Variable), _ => LibraryActions.CopyValueOf(Variable!, CopyMarkedAsync(clipboard)));
        CopyVariableNameAction = _bound.Add(LibraryActions.CopyVariableName, _ => LibraryActions.CheckVariable(Variable), _ => LibraryActions.CopyNameOf(Variable!, clipboard));
        CopyLinesAction = _bound.Add(LibraryActions.CopyLines, LibraryActions.CheckLines, group => LibraryActions.CopyLinesOf(group, clipboard));
        CopyNameAction = _bound.Add(LibraryActions.CopyName, null, group => LibraryActions.CopyGroupName(group, clipboard));
        CopyLinkAction = _bound.Add(LibraryActions.CopyLink, null, group => LibraryActions.CopyLinkTo(connection, group, clipboard));
        OpenAction = _bound.Add(LibraryActions.Open, null, group => LibraryActions.OpenGroup(connection, group, launcher));
    }

    public RowSelection<LibraryRowViewModel> Selection { get; }

    public LibraryRowViewModel? Selected => Selection.Selected;

    public bool HasSelection => Selection.HasSelection;

    /// <summary>The variables (<see cref="LibraryVariableRow"/>), by name, with the cursor.</summary>
    public LinkCursor Links { get; }

    /// <summary>The same, for the table: only what changed is taken out or put in.</summary>
    [ObservableProperty]
    public partial ObservableCollection<CursorItem> Variables { get; private set; } = [];

    public BoundAction EditAction { get; }

    /// <summary>Why the group cannot be edited here; null when it can, or that is not known.</summary>
    public string? EditReason => EditAction.UnavailableReason;

    /// <summary>Opens the Edit dialog.</summary>
    public GroupEditing Editing { get; }

    public BoundAction CopyValueAction { get; }

    public BoundAction CopyVariableNameAction { get; }

    public BoundAction CopyLinesAction { get; }

    public BoundAction CopyNameAction { get; }

    public BoundAction CopyLinkAction { get; }

    public BoundAction OpenAction { get; }

    /// <summary>The Copy button's lines: of the variable, then of the group.</summary>
    public IReadOnlyList<MenuEntry> CopyEntries => HasSelection
        ?
        [
            MenuEntry.For(CopyValueAction),
            MenuEntry.For(CopyVariableNameAction),
            MenuEntry.For(CopyLinesAction) with { StartsGroup = true },
            MenuEntry.For(CopyNameAction),
            MenuEntry.For(CopyLinkAction),
        ]
        : [];

    /// <summary>The group's name.</summary>
    public string Title => Selected?.Name ?? string.Empty;

    public string? Description => Selected?.Group is { Description.Length: > 0 } group ? group.Description : null;

    public string? ChangedText => Selected?.Group is { } group ? LibraryRules.ChangedText(group, _panel.Now) : null;

    /// <summary>That it is linked to a vault, or that other projects use it; else null.</summary>
    public string? NoteText => Selected?.Group is { } group ? LibraryRules.NoteText(group) : null;

    public bool HasVariables => Links.HasItems;

    /// <summary>"The group has no variables."; else null.</summary>
    public string? EmptyText => HasSelection && !HasVariables ? "The group has no variables." : null;

    /// <summary>The latest read of the list failed: the time in the header stands out.</summary>
    public bool IsReadOld => HasSelection && _panel.Error is not null;

    // The variable under the cursor.
    private LibraryVariable? Variable => VariableRow?.Variable;

    private LibraryVariableRow? VariableRow => Links.Current?.Value as LibraryVariableRow;

    internal bool CanStart(string name) => _bound.CanRun(name);

    /// <summary>
    /// Starts a named action on the group. <c>copy-id</c> is the Ctrl+C key and nothing else: the value of the variable under the
    /// cursor while the pane has the keyboard, else the group's name.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(SelectVariableAction, StringComparison.OrdinalIgnoreCase))
        {
            var wanted = name[SelectVariableAction.Length..].Trim();
            return Links.Items.FirstOrDefault(i => string.Equals(((LibraryVariableRow)i.Value).Variable.Name, wanted, StringComparison.OrdinalIgnoreCase)) is { } item
                && Links.MoveTo(item.Value);
        }

        if (!string.Equals(name, CopyActions.IdName, StringComparison.OrdinalIgnoreCase))
        {
            return _bound.Start(name);
        }

        return _panes.IsDetailFocused && Variable is not null ? CopyValue() : _bound.Start(LibraryActions.CopyName.Name);
    }

    /// <summary>
    /// Shows the variables with what the filter finds now. The cursor goes to the first one found, so it is in view and can be
    /// copied at once, but a refresh never moves it: Enter copies what the person chose, or nothing.
    /// </summary>
    internal void ShowVariables(VariablesChange change)
    {
        var words = LibraryRules.Words(_panel.Filter);
        var variables = Selected?.Group?.Variables ?? [];
        if (change == VariablesChange.Group)
        {
            _rows.Clear();
        }

        List<LibraryVariableRow> rows = [];
        foreach (var variable in variables)
        {
            if (_rows.TryGetValue(variable.Name, out var row))
            {
                row.Update(variable, words);
            }
            else
            {
                _rows[variable.Name] = row = new LibraryVariableRow(variable, words);
            }

            rows.Add(row);
        }

        if (_rows.Count > rows.Count)
        {
            var names = variables.Select(v => v.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var gone in _rows.Keys.Where(name => !names.Contains(name)).ToList())
            {
                _rows.Remove(gone);
            }
        }

        _isShowing = true;
        Links.Reset(rows, keep: change != VariablesChange.Group);
        if (change != VariablesChange.Refresh && VariableRow is not { IsFound: true } && rows.FirstOrDefault(r => r.IsFound) is { } found)
        {
            Links.MoveTo(found);
        }

        _isShowing = false;
        if (change == VariablesChange.Group)
        {
            Variables = [.. Links.Items];
        }
        else
        {
            KeyedListDiffer.Apply(Variables, Links.Items, item => item);
        }

        OnPropertyChanged(nameof(HasVariables));
        OnPropertyChanged(nameof(EmptyText));
    }

    internal void RefreshRead() => OnPropertyChanged(nameof(IsReadOld));

    public void Dispose()
    {
        Editing.Stop();
        Links.PropertyChanged -= OnCursorChanged;
        Selection.SelectionChanged -= OnSelectionChanged;
        Selection.SelectedRowChanged -= OnSelectedRowChanged;
        Selection.Dispose();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
        Editing.Stop();
        ShowVariables(VariablesChange.Group);
        Shown();
    }

    // A refresh updates the row in place, its group last.
    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryRowViewModel.Group))
        {
            ShowVariables(VariablesChange.Refresh);
            Shown();
        }
    }

    private void OnCursorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LinkCursor.Current))
        {
            MarkCopied(null);
            if (!_isShowing)
            {
                // A variable chosen by key or click makes the group theirs too: a refresh does not put another in its place.
                Selection.Claim();
            }

            _bound.Refresh();
            OnPropertyChanged(nameof(CopyEntries));
        }
    }

    private void Shown()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(ChangedText));
        OnPropertyChanged(nameof(NoteText));
        OnPropertyChanged(nameof(CopyEntries));
        OnPropertyChanged(nameof(EditReason));
        RefreshRead();
        _bound.Refresh();
    }

    private Task OpenGroupAsync(object value)
    {
        _ = _bound.Start(LibraryActions.Open.Name);
        return Task.CompletedTask;
    }

    // The toast may not say which variable it was: the row does.
    private Func<string, Task<bool>> CopyMarkedAsync(ITextClipboard clipboard)
    {
        var row = VariableRow;
        return async text =>
        {
            var copied = await clipboard.SetTextAsync(text);
            MarkCopied(copied && row == VariableRow ? row : null);
            return copied;
        };
    }

    private void MarkCopied(LibraryVariableRow? copied)
    {
        _copied?.IsCopied = false;
        _copied = copied;
        copied?.IsCopied = true;
    }

    private Task CopyValueAsync(object value)
    {
        _ = CopyValue();
        return Task.CompletedTask;
    }

    // A value that cannot be copied says why: nothing on the clipboard must not look like something.
    private bool CopyValue()
    {
        if (CopyValueAction.UnavailableReason is { } reason)
        {
            _panes.Notice = reason;
            return true;
        }

        return _bound.Start(LibraryActions.CopyValue.Name);
    }
}
