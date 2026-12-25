using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The Releases page: each relevant sprint's version line (releasing, test, development) with its freeze and expected
/// Prod day, the line's versions as rows with one cell per environment, and the selected version's pane on the right
/// (where it is deployed, and its contents read on demand). Exists only for a connection whose profile has
/// <c>versioning</c> (<see cref="ReleasesFeature"/>).
/// </summary>
public sealed class ReleasesViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IPanePage, IDisposable
{
    /// <summary><c>--action select-version</c> selects the first row; <c>select-version:v2.7.1</c> that version (a next one by its name too).</summary>
    public const string SelectAction = "select-version";

    /// <summary><c>--action show-earlier-sprint</c> opens the sprint before the first one shown, as its button does.</summary>
    public const string ShowEarlierAction = "show-earlier-sprint";

    /// <summary><c>--action show-later-sprint</c> opens the sprint after the last one shown, as its button does.</summary>
    public const string ShowLaterAction = "show-later-sprint";

    /// <summary>Opens the dialog of a new tag (<c>--action</c> and the palette).</summary>
    public const string NewTagAction = "new-tag";

    private bool _isShown;

    /// <param name="connection">The connection (its profile has <c>versioning</c>).</param>
    /// <param name="services">The app's services.</param>
    /// <param name="panes">The window's pane focus; a new one when left out (tests).</param>
    public ReleasesViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Panes = panes ?? new PaneFocus();
        Board = new ReleaseBoard(connection, services, Panes.Opener);
        ListPane = new ListPaneWidth(services.Settings);
        Board.Detail.Selection.SelectionChanged += OnSelectionChanged;
    }

    public ReleaseBoard Board { get; }

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    public PaneFocus Panes { get; }

    /// <inheritdoc />
    public ProjectSwitch? Projects => Panes.Projects;

    /// <summary>What the keys act on: the selected version (<c>v2.8.0</c>), or null.</summary>
    public string? SubjectName => Board.Detail.Selected?.Name;

    public IPaneSubject? Subject => Board.Detail.Selected;

    public void ClaimSelection() => Board.Detail.Selection.Claim();

    public object? SubjectContent => Board.Detail.Selected is null ? null : Board.Detail;

    /// <summary>The version pane's links: the work items of its contents.</summary>
    public IPaneLinks? Links => Board.Detail.HasSelection ? Board.Detail.Links : null;

    public object? MoveSelection(int delta) => Board.Detail.Selection.Move(delta);

    public void OnShown()
    {
        _isShown = true;
        Board.IsPageVisible = true;
    }

    public void OnHidden()
    {
        _isShown = false;
        Board.IsPageVisible = false;
    }

    public void Refresh() => Board.Refresh();

    /// <summary>Completes once the data has loaded and the selected version's contents are read (for a screenshot).</summary>
    public async Task WhenLoadedAsync()
    {
        await Board.WhenLoadedAsync();
        await Task.Yield();
        await Board.Detail.ContentsLoad.Loaded;
    }

    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(SelectAction, StringComparison.OrdinalIgnoreCase))
        {
            return Select(name[SelectAction.Length..]);
        }

        if (string.Equals(name, ShowEarlierAction, StringComparison.OrdinalIgnoreCase))
        {
            return Board.CanShowEarlier && Run(Board.ShowEarlier);
        }

        if (string.Equals(name, ShowLaterAction, StringComparison.OrdinalIgnoreCase))
        {
            return Board.CanShowLater && Run(Board.ShowLater);
        }

        if (string.Equals(name, NewTagAction, StringComparison.OrdinalIgnoreCase))
        {
            return Run(() => Board.NewTagCommand.Execute(null));
        }

        return Board.Detail.StartAction(name);
    }

    public void Dispose()
    {
        Board.Detail.Selection.SelectionChanged -= OnSelectionChanged;
        Board.Dispose();
    }

    private static bool Run(Action action)
    {
        action();
        return true;
    }

    // "" selects the first row; ":v2.7.1" that version.
    private bool Select(string rest)
    {
        var rows = Board.VisibleRows();
        ReleaseRowViewModel? row;
        if (rest.Length == 0)
        {
            row = rows.Count > 0 ? rows[0] : null;
        }
        else if (rest[0] == ':')
        {
            return Board.Select(rest[1..].Trim());
        }
        else
        {
            return false;
        }

        if (row is null)
        {
            return false;
        }

        Board.Detail.Selection.SelectRow(row);
        return true;
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(SubjectName));
        OnPropertyChanged(nameof(Subject));
        if (_isShown && !Board.Detail.HasSelection && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }
}
