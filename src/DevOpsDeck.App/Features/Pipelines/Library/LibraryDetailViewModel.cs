using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>
/// The selected variable group: who changed it, and its variables as a table with a cursor (j/k, or a click), whose value
/// Enter and Ctrl+C copy. It reads nothing of its own: the list came with everything.
/// </summary>
public sealed partial class LibraryDetailViewModel : ObservableObject, IDisposable
{
    /// <summary><c>--action select-variable:Log.Level</c>: puts the cursor on that variable.</summary>
    public const string SelectVariableAction = "select-variable:";

    private readonly LibraryPanel _panel;
    private readonly PaneFocus _panes;
    private readonly BoundActions<LibraryGroup> _bound;

    public LibraryDetailViewModel(LibraryPanel panel, AppServices services, PaneFocus panes, Func<IReadOnlyList<LibraryRowViewModel>> rows)
    {
        _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        _panes = panes ?? throw new ArgumentNullException(nameof(panes));
        ArgumentNullException.ThrowIfNull(services);
        Selection = new RowSelection<LibraryRowViewModel>(rows, row => row.Id);
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;
        Links = new LinkCursor(CopyValueAsync) { Noun = "variable" };
        Links.PropertyChanged += OnCursorChanged;
        var (clipboard, launcher, connection) = (services.Clipboard, services.Launcher, panel.Connection);
        _bound = new BoundActions<LibraryGroup>(services.Actions, () => Selected?.Group, Selection.Claim, () => connection);
        CopyValueAction = _bound.Add(LibraryActions.CopyValue, _ => LibraryActions.CheckValue(Variable), _ => LibraryActions.CopyValueOf(Variable!, clipboard));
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
    private LibraryVariable? Variable => (Links.Current?.Value as LibraryVariableRow)?.Variable;

    internal bool CanStart(string name) => _bound.CanRun(name);

    /// <summary>
    /// Starts a named action on the group. <c>copy-id</c> (Ctrl+C) copies the value of the variable under the cursor while the
    /// pane has the keyboard, else the group's name.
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

        return LibraryActions.CopyName.Is(name) && _panes.IsDetailFocused && Variable is not null
            ? CopyValue()
            : _bound.Start(name);
    }

    /// <summary>
    /// Shows the variables with what the filter finds now. The cursor goes to the first one found, so it is in view and can be
    /// copied at once, unless it is on one already.
    /// </summary>
    internal void ShowVariables(bool keepCursor)
    {
        var words = LibraryRules.Words(_panel.Filter);
        Links.Reset(
            (Selected?.Group?.Variables ?? []).Select(v => new LibraryVariableRow(v, words)),
            keepCursor,
            (a, b) => a is LibraryVariableRow x && b is LibraryVariableRow y && x.Variable.Name == y.Variable.Name);
        if (Links.Current?.Value is not LibraryVariableRow { IsFound: true }
            && Links.Items.FirstOrDefault(i => i.Value is LibraryVariableRow { IsFound: true }) is { } found)
        {
            Links.MoveTo(found.Value);
        }

        OnPropertyChanged(nameof(HasVariables));
        OnPropertyChanged(nameof(EmptyText));
    }

    internal void RefreshRead() => OnPropertyChanged(nameof(IsReadOld));

    public void Dispose()
    {
        Links.PropertyChanged -= OnCursorChanged;
        Selection.SelectionChanged -= OnSelectionChanged;
        Selection.SelectedRowChanged -= OnSelectedRowChanged;
        Selection.Dispose();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
        ShowVariables(keepCursor: false);
        Shown();
    }

    // A refresh updates the row in place, its group last.
    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryRowViewModel.Group))
        {
            ShowVariables(keepCursor: true);
            Shown();
        }
    }

    private void OnCursorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LinkCursor.Current))
        {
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
        RefreshRead();
        _bound.Refresh();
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
