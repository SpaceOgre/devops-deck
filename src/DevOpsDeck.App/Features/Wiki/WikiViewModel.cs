using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>The Wiki page: the project's wikis as a tree of pages, and the page being read.</summary>
public sealed class WikiViewModel : ObservableObject, IPageLifecycle, IRefreshable, ILoadingPage, IActionPage, IPanePage, IItemListPage, IDisposable
{
    /// <summary><c>--action open-page:/How we work/On call</c> shows that page (with <c>#a heading</c>, there).</summary>
    public const string OpenPageAction = "open-page:";

    /// <summary><c>--action wiki:Orders handbook</c> shows that wiki.</summary>
    public const string WikiAction = "wiki:";

    /// <summary><c>--action find:call</c> looks for pages.</summary>
    public const string FindAction = "find:";

    /// <summary><c>--action toggle-page</c> opens or closes the selected row.</summary>
    public const string ToggleAction = "toggle-page";

    /// <summary><c>edit-page:</c> and a wiki tab's item id: opens that page to be written in.</summary>
    public const string EditPageAction = "edit-page:";

    /// <summary><c>new-below:</c> and a wiki tab's item id: asks for a page below it.</summary>
    public const string NewBelowAction = "new-below:";

    /// <summary><c>--action write:</c> puts a text at the end of the page being written.</summary>
    public const string WriteAction = "write:";

    private bool _isShown;

    public WikiViewModel(ActiveConnection connection, AppServices services, PaneFocus? panes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Panes = panes ?? new PaneFocus();
        Board = new WikiBoard(connection, services, Panes);
        ListPane = new ListPaneWidth(services.Settings);
        Board.Selection.SelectionChanged += OnSelectionChanged;
        Board.Editing.PropertyChanged += OnEditingChanged;
    }

    /// <summary>The page being written takes the whole page.</summary>
    public bool HasList => !Board.Editing.IsOpen;

    public WikiBoard Board { get; }

    /// <summary>The list pane's saved width, shared with the other pages that have one.</summary>
    public ListPaneWidth ListPane { get; }

    public PaneFocus Panes { get; }

    /// <summary>None while a page is written: that takes the whole page, the row too.</summary>
    public ProjectSwitch? Projects => HasList ? Panes.Projects : null;

    public string? SubjectName => Board.Editing.Editor?.Title ?? Board.Selection.Selected?.SubjectName;

    public IPaneSubject? Subject => HasList ? Board.Selection.Selected : null;

    public void ClaimSelection() => Board.Selection.Claim();

    public object? SubjectContent => Board.Editing.Editor ?? (Board.Detail.HasPage ? (object)Board.Detail : null);

    public IPaneLinks? Links => null;

    /// <summary>Raised when the box for finding a page should take the keyboard.</summary>
    public event EventHandler? FindFocusRequested;

    public void RequestFindFocus() => FindFocusRequested?.Invoke(this, EventArgs.Empty);

    public object? MoveSelection(int delta) => Board.Selection.Move(delta);

    public bool FoldSelection(int direction) => Board.Fold(direction);

    public bool Lists(ItemRef item) => Board.RowOf(item) is not null;

    public bool SelectItem(ItemRef item)
    {
        if (Board.RowOf(item) is not { } row)
        {
            return false;
        }

        Board.Selection.SelectRow(row);
        return true;
    }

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

    public Task WhenLoadedAsync() => Board.WhenLoadedAsync();

    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Board.Editing.Editor is { } editor)
        {
            if (After(name, WriteAction) is { } more)
            {
                editor.Text += more.Replace("\\n", "\n", StringComparison.Ordinal);
                return true;
            }

            if (editor.StartAction(name))
            {
                return true;
            }
        }

        if ((After(name, EditPageAction) ?? After(name, NewBelowAction)) is { } id)
        {
            if (WikiLink.OfItemId(id) is not { } link)
            {
                return false;
            }

            _ = Board.EditAsync(link, newBelow: After(name, NewBelowAction) is not null);
            return true;
        }

        if (WikiActions.NewPage.Is(name))
        {
            if (!Board.NewPageCommand.CanExecute(null))
            {
                return false;
            }

            Board.NewPageCommand.Execute(null);
            return true;
        }

        if (After(name, OpenPageAction) is { } page)
        {
            var hash = page.IndexOf('#', StringComparison.Ordinal);
            var path = "/" + (hash < 0 ? page : page[..hash]).Trim().Trim('/');
            return Board.Place is { } place && Board.OpenPage(new WikiLink(place.Wiki.Name, path, null, place.Branch, hash < 0 ? null : page[(hash + 1)..]));
        }

        if (After(name, WikiAction) is { } wiki)
        {
            if (Board.Places.FirstOrDefault(p => string.Equals(p.Name, wiki.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } chosen)
            {
                return false;
            }

            Board.Place = chosen;
            return true;
        }

        if (After(name, FindAction) is { } text)
        {
            Board.FindText = text;
            return true;
        }

        if (string.Equals(name, ToggleAction, StringComparison.OrdinalIgnoreCase))
        {
            if (Board.Selection.Selected is not { CanToggle: true } row)
            {
                return false;
            }

            Board.Toggle(row);
            return true;
        }

        return Board.Detail.StartAction(name);
    }

    public void Dispose()
    {
        Board.Selection.SelectionChanged -= OnSelectionChanged;
        Board.Editing.PropertyChanged -= OnEditingChanged;
        Board.Dispose();
    }

    private static string? After(string name, string prefix) =>
        name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..] : null;

    private void OnEditingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WikiEditing.IsOpen))
        {
            return;
        }

        foreach (var name in new[] { nameof(HasList), nameof(SubjectName), nameof(Subject), nameof(SubjectContent) })
        {
            OnPropertyChanged(new PropertyChangedEventArgs(name));
        }

        if (HasList && _isShown)
        {
            Panes.Focus(Pane.Detail);
        }
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(SubjectName)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Subject)));
        if (_isShown && !Board.Selection.HasSelection && Panes.IsDetailFocused)
        {
            Panes.Focus(Pane.List);
        }
    }
}
