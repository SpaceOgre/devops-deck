using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The Deployments page. Keys beyond the list's, as on the Pull requests page: <c>/</c> (typed, so it works on any keyboard
/// layout) or Ctrl+F focuses the filter box, and Esc there gives the keyboard back to the selected row.
/// </summary>
public partial class DeploymentsView : UserControl
{
    private DeploymentsViewModel? _page;

    public DeploymentsView()
    {
        InitializeComponent();
        ListPaneSplitter.Attach(Panes, Splitter, () => Page?.ListPane);

        ListFrame.SizeChanged += (_, _) => ChooseForm();

        ListKeyboard.Attach(
            this,
            () => Page,
            () => Page is { } page ? DeploymentsKeyboard.MapFor(page) : new PaneKeyMap(null, null, []),
            ListFrame,
            DetailFrame);

        // Added after the key router, so it runs first (handlers of one element tunnel last added first): Enter on the
        // "Waiting for others" header opens or closes it, not the detail pane.
        AddHandler(KeyDownEvent, OnHeaderKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
    }

    private DeploymentsViewModel? Page => DataContext as DeploymentsViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _page?.FilterFocusRequested -= OnFilterFocusRequested;
        _page = Page;
        _page?.FilterFocusRequested += OnFilterFocusRequested;
        ChooseForm();
    }

    /// <summary>The narrowest list pane that shows <paramref name="columns"/> environments as cards, from the tokens.</summary>
    public static double CardsFrom(int columns, Func<string, object?> resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        var (edge, list, row) = ((Thickness)resource("Edge.Right")!, (Thickness)resource("Inset.1")!, (Thickness)resource("Inset.Row")!);
        return (columns * (double)resource("Size.EnvironmentCard.Min")!) + ((columns - 1) * (double)resource("Space.2")!)
            + edge.Left + edge.Right + list.Left + list.Right + row.Left + row.Right;
    }

    // Cards when the list holds a column per environment, else rows. The list's own width decides, which neither form changes.
    private void ChooseForm()
    {
        if (Page?.Targets is not { } targets || ListFrame.Bounds.Width <= 0 || TopLevel.GetTopLevel(this) is not { } window)
        {
            return;
        }

        var cards = targets.Columns.Count > 0 && ListFrame.Bounds.Width >= CardsFrom(targets.Columns.Count, key => this.FindResource(key));
        if (cards == targets.ShowsCards)
        {
            return;
        }

        // The keyboard stays on the selected target: its item in the other form takes it.
        var onRow = window.FocusManager?.GetFocusedElement() is ListBoxItem item && TargetGroups.IsVisualAncestorOf(item);
        targets.ShowsCards = cards;
        if (onRow)
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (Page?.Selected is { } row)
                    {
                        ListKeyboard.FocusRow(this, row);
                    }
                },
                DispatcherPriority.Input);
        }
    }

    // The palette closes first; focus the box once it has.
    private void OnFilterFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(FocusSearch, DispatcherPriority.Input);

    private void OnHeaderKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && e.Source is Button { Name: "OthersHeader" } && Page?.Approvals is { } approvals)
        {
            approvals.IsOthersOpen = !approvals.IsOthersOpen;
            e.Handled = true;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            FocusSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && e.Source == SearchBox)
        {
            if (Page?.Selected is { } row)
            {
                ListKeyboard.FocusRow(this, row);
            }
            else
            {
                Focus();
            }

            e.Handled = true;
        }
    }

    // "/" is typed text, not a key: on many layouts it needs Shift (Swedish: Shift+7), so it is read as text input.
    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (e.Text == "/" && e.Source is not TextBox)
        {
            FocusSearch();
            e.Handled = true;
        }
    }

    private void FocusSearch()
    {
        SearchBox.Focus(NavigationMethod.Tab);
        SearchBox.SelectAll();
    }
}
