using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diagrams;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// The keys of a page with a list and a detail pane, through the router (<see cref="PaneKeys"/>): every key is asked
/// of the focused pane only (<see cref="PaneFocus"/>), j/k and the arrows move the selection in the list (and the
/// keyboard focus with it, across lists) or the link cursor in the detail pane, and the slice's other keys start an
/// action on the selection. Attached as a tunnelling handler so the list boxes do not swallow the keys first; text
/// boxes keep their keys, and the palette and dialogs are outside the page. Ctrl+C and Ctrl+Shift+C copy the selected
/// row's id and link (<see cref="CopyActions"/>) unless text is selected in the pane (a header's
/// <see cref="SelectableTextBlock"/>, a <see cref="MarkdownView"/>, a <see cref="DiffView"/>): then the selected text is copied, as anywhere else.
/// It also keeps the pane focus and the keyboard focus in step: a click or a focused control in a pane focuses that
/// pane, and a focus moved by a key or an action moves the keyboard focus into the pane (<see cref="PaneFrame"/>).
/// </summary>
public static class ListKeyboard
{
    /// <summary>
    /// A command Esc runs before the router sees it, while the keyboard focus is in the control that carries it (or that
    /// control is inside the focused element, such as a pane's frame) and the command can run: a part of a detail pane
    /// that Esc leaves first, such as a pipeline job's log, which goes back to the run's stages. When it cannot run, Esc is
    /// the router's as before.
    /// </summary>
    public static readonly AttachedProperty<ICommand?> EscapeCommandProperty =
        AvaloniaProperty.RegisterAttached<Control, ICommand?>("EscapeCommand", typeof(ListKeyboard));

    public static ICommand? GetEscapeCommand(Control control) => control.GetValue(EscapeCommandProperty);

    public static void SetEscapeCommand(Control control, ICommand? value) => control.SetValue(EscapeCommandProperty, value);

    /// <param name="root">The page's view.</param>
    /// <param name="page">The page, or null while its keys are off (a page dialog is open).</param>
    /// <param name="map">The page's keys now: the selection's kind and every kind it shows.</param>
    /// <param name="list">The list pane's frame.</param>
    /// <param name="detail">The detail pane's frame.</param>
    public static void Attach(Control root, Func<IPanePage?> page, Func<PaneKeyMap> map, PaneFrame list, PaneFrame detail)
    {
        ArgumentNullException.ThrowIfNull(list);
        AttachPanes(root, page, map, list, detail);
    }

    /// <summary>
    /// The keys of a page without a list (<see cref="IPanePage.HasList"/> false: Settings), whose content is all one pane,
    /// <paramref name="page"/>'s frame: the side pane opens beside it (in a narrow window, over it), and of the router's keys
    /// only the side pane's apply while the page has the focus (<see cref="PaneKeyMap.NoList"/>); its own controls keep the
    /// rest. A click or the keyboard focus in the page focuses it, as in a detail pane.
    /// </summary>
    /// <param name="root">The page's view.</param>
    /// <param name="page">The page, or null while its keys are off.</param>
    /// <param name="frame">The page's frame, its one pane.</param>
    public static void AttachPage(Control root, Func<IPanePage?> page, PaneFrame frame) =>
        AttachPanes(root, page, () => new PaneKeyMap(page()?.SubjectName, null, []) { NoList = true }, null, frame);

    private static void AttachPanes(Control root, Func<IPanePage?> page, Func<PaneKeyMap> map, PaneFrame? list, PaneFrame detail)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(detail);
        root.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) =>
            {
                if (page() is not { } current)
                {
                    return;
                }

                // While the side pane has the focus its tab is the subject (the keyboard focus may still be here).
                var panes = current.Panes;
                if (panes.Side is { Main: { } main } beside)
                {
                    // An item has the main area: this page's selection is a tab of the side pane, whose keys are the page's.
                    HandleKey(root, panes.IsSideFocused && beside is IPanePage shown ? shown : main, beside.KeyMap(), e);
                    return;
                }

                IPanePage target = panes.IsSideFocused && panes.Side is IPanePage side ? side : current;
                HandleKey(
                    root,
                    target,
                    map() with { Side = panes.Side?.Keys, ListHidden = panes.IsListHidden, SideHidden = panes.IsSideHidden, ViewCount = current.Views?.Tabs.Count ?? 0, ProjectChoices = current.ProjectChoices, IsExpanded = panes.IsExpanded },
                    e);
            },
            RoutingStrategies.Tunnel);
        if (list is not null)
        {
            RowContextMenu.Attach(root, name => page()?.StartAction(name) == true);
        }

        // A narrow window draws the side pane's strip above the detail pane (the stage).
        PaneStage.AttachDetail(detail);
        if (list is not null)
        {
            Follow(list, Pane.List, page);
        }

        Follow(detail, Pane.Detail, page);

        PaneFocus? panes = null;
        void OnFocusMoved(object? sender, Pane pane)
        {
            var beside = panes is { IsItemInMain: true, IsPageBeside: true };
            if (beside ? pane != Pane.Side : pane == Pane.Side || panes?.IsItemInMain == true)
            {
                // The side pane's own view moves the keyboard focus into it, and the main area's into the item there.
                return;
            }

            var frame = beside || pane == Pane.Detail || list is null ? detail : list;
            if (panes?.MovesToRows != true && IsWithin(frame, TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() as Visual))
            {
                return;
            }

            // A move a click or the app itself started shows no focus ring; one a key started does.
            var method = panes?.MovedWithoutRing == true ? NavigationMethod.Pointer : NavigationMethod.Directional;
            if (pane != Pane.List || list is null || !FocusSelectedRow(list, method))
            {
                frame.Focus(method);
            }
        }

        // The page's keys for the side pane's own view, while the page's selection is a tab there.
        Func<PaneKeyMap?> keys = () => page() is null ? null : map();

        void Watch()
        {
            panes?.FocusMoved -= OnFocusMoved;
            if (panes?.PageKeys == keys)
            {
                panes.PageKeys = null;
            }

            panes = (root.IsAttachedToVisualTree() ? page() : null)?.Panes;
            panes?.FocusMoved += OnFocusMoved;
            panes?.PageKeys = keys;
        }

        root.AttachedToVisualTree += (_, _) => Watch();
        root.DetachedFromVisualTree += (_, _) => Watch();
        root.DataContextChanged += (_, _) => Watch();
    }

    /// <summary>
    /// A combo box, an auto-complete box or one of our pickers (<see cref="SearchPicker"/>, <see cref="ComboField"/>,
    /// <see cref="CheckListPicker"/>: the profile forms' pick lists), or a part of one: it keeps its keys.
    /// </summary>
    public static bool IsDropDown(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().Any(v => v is ComboBox or AutoCompleteBox or SearchPicker or ComboField or CheckListPicker) == true;

    /// <summary>
    /// Routes one key of a pane (<see cref="PaneKeys.Route"/> with the focused pane) and does it on
    /// <paramref name="target"/>, the focused subject's page: the page for the list and the detail pane, the side pane for
    /// its tab. Text boxes and drop-downs (<see cref="IsDropDown"/>) keep their keys, except Ctrl+1 to Ctrl+3 (the page's
    /// views) and Ctrl+B (hide or show the list, as VS Code toggles its side bar from an editor): a text box gives neither a
    /// meaning; Ctrl+Alt+B stays the text
    /// box's, because on some layouts it is AltGr+B
    /// and types a character. Ctrl+C copies selected text under <paramref name="root"/> first.
    /// </summary>
    public static void HandleKey(Control root, IPanePage target, PaneKeyMap map, KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(e);
        // An open menu's keys are the menu's (MenuKeys). It is a window of its own, but its keys pass the page it was opened from.
        if (e.Handled || MenuKeys.MenuOf(e.Source) is not null || (KeepsKeys(e.Source) && !PassesTextBoxes(e)))
        {
            return;
        }

        if (KeyRepeat.IsSpent(root, e))
        {
            e.Handled = true;
            return;
        }

        if (InFindBox(e.Source) && !PassesTextBoxes(e))
        {
            // The find row (its text box, match case box and buttons) keeps every key a text box keeps: a
            // letter or a digit there never starts an action (its Esc closes it, FindBox).
            return;
        }

        if (PressesTab(e))
        {
            return;
        }

        if (PressesRowButton(e))
        {
            // A held key presses it once.
            e.Handled = KeyRepeat.IsRepeat(root, e);
            return;
        }

        if ((e.Key, e.KeyModifiers) == (Key.Escape, KeyModifiers.None) && EscapeCommandFor(e.Source as Visual) is { } escape)
        {
            target.Panes.Notice = null;
            escape.Execute(null);
            e.Handled = true;
            return;
        }

        var route = PaneKeys.Route(target.Panes.Focused, e.Key, e.KeyModifiers, map);
        if (root.GetValue(PaneStage.ExpansionActiveProperty) && e.Key != Key.Escape
            && route.Kind is KeyRouteKind.FocusPane or KeyRouteKind.MoveTab or KeyRouteKind.CloseTab or KeyRouteKind.ToggleList or KeyRouteKind.ToggleSide
                or KeyRouteKind.ChooseView or KeyRouteKind.ChooseProject or KeyRouteKind.ToggleMain)
        {
            e.Handled = true;
            return;
        }

        if (route.Kind is KeyRouteKind.FoldLink or KeyRouteKind.FoldRow && (e.Source as Visual)?.GetSelfAndVisualAncestors().Any(v => v is TabBar or ItemTabStrip) == true)
        {
            // A tab bar and the side pane's tab strip move between their tabs with Left and Right.
            return;
        }

        if (route.Kind is KeyRouteKind.Action or KeyRouteKind.ChooseView or KeyRouteKind.ChooseProject or KeyRouteKind.ToggleMain or KeyRouteKind.BackFromMain && KeyRepeat.IsRepeat(root, e))
        {
            // A held action or view key acts once: its repeats are swallowed (moving keys, j/k and the arrows, still repeat).
            e.Handled = true;
            return;
        }

        if (route.Kind == KeyRouteKind.BackFromMain)
        {
            // One press, one step: a diff closed, or one step back. The focus is then in another pane, whose Esc is a new press.
            KeyRepeat.Spend(root);
        }

        if (route.Kind == KeyRouteKind.Copy)
        {
            target.Panes.Notice = null;

            // Selected text is copied (by the control that holds it, else here); else the subject's id or link.
            switch (SelectedText(root, e.Source))
            {
                case TextSelection.InFocus:
                    return;
                case TextSelection.Elsewhere when route.Name == CopyActions.IdName:
                    _ = root.GetVisualDescendants().OfType<MarkdownView>().FirstOrDefault(m => m.IsEffectivelyVisible && m.HasTextSelection) is { } markdown
                        ? markdown.CopySelectionAsync()
                        : root.GetVisualDescendants().OfType<DiffView>().First(d => d.IsEffectivelyVisible && d.HasSelection).CopySelectionAsync();
                    e.Handled = true;
                    return;
            }
        }

        e.Handled = PaneKeys.Apply(route, target, out var row);
        if (row is not null)
        {
            FocusRow(root, row);
        }
        else if (e.Handled && route.Kind == KeyRouteKind.MoveLink && (e.Source as Visual)?.FindAncestorOfType<ActionRow>() is { } buttons)
        {
            // The cursor went to a link: from here Enter opens that, not the button that had the keyboard.
            _ = buttons.FindAncestorOfType<PaneFrame>()?.Focus(NavigationMethod.Directional);
        }
    }

    /// <summary>
    /// The class of a small box of buttons that keeps its keys: its keys pass the page it was opened from.
    /// </summary>
    public const string KeepsItsKeys = "keeps-keys";

    // A text box, such a box, and a drop-down (IsDropDown, open or closed: its arrows, Enter, Space, F6 and type-ahead letters such as
    // l choose in it), keep their keys; the page's own key handler gives Esc in a closed drop-down back to the selected row.
    private static bool KeepsKeys(object? source) =>
        source is TextBox || IsDropDown(source)
        || (source as Visual)?.GetSelfAndVisualAncestors().Any(v => v is Control control && control.Classes.Contains(KeepsItsKeys)) == true;

    private static bool PassesTextBoxes(KeyEventArgs e) =>
        (e.Key, e.KeyModifiers) == (Key.B, KeyModifiers.Control) || PaneKeys.ViewFor(e.Key, e.KeyModifiers) != 0;

    // Enter or Space on a tab with the keyboard focus is the tab's: it shows what the tab names. A pane's tab or an item
    // tab that is already shown has nothing to do with them, and keeps the focus after a click, so there they stay the
    // pane's (Enter opens what is under the cursor). A page's view tab takes them always: choosing it gives the list the
    // focus. The item tab strip's "+N" button opens its menu with them.
    private static bool PressesTab(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Enter or Key.Space) || e.Source is not Visual source)
        {
            return false;
        }

        if (source.FindAncestorOfType<TabBarItem>(includeSelf: true) is { } section)
        {
            return !section.IsSelected || section.FindAncestorOfType<PageToolbar>() is not null;
        }

        return source.FindAncestorOfType<ItemTab>(includeSelf: true) is { } item
            ? !item.IsActive
            : source is Button && source.FindAncestorOfType<ItemTabStrip>() is not null;
    }

    /// <summary>Whether Enter or Space is pressed on a button of <paramref name="bar"/>, which it presses: the router leaves it.</summary>
    public static bool PressesButtonIn(Visual bar, KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(bar);
        ArgumentNullException.ThrowIfNull(e);
        return e.KeyModifiers == KeyModifiers.None && (e.Key is Key.Enter or Key.Space)
            && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { } button && (ReferenceEquals(button, bar) || bar.IsVisualAncestorOf(button));
    }

    /// <summary>The class of a button outside an <see cref="ActionRow"/> that Enter presses while it shows the focus ring.</summary>
    public const string PressedByEnter = "pressed-by-enter";

    // A button of a pane's ActionRow, a diagram's in a text or one of the class PressedByEnter, that shows the focus ring (reached with Tab) is pressed by Enter, and Alt+Down opens
    // its menu. After a click it has no ring, and the keys stay the pane's.
    private static bool PressesRowButton(KeyEventArgs e) =>
        e.Source is Button button && (button.FindAncestorOfType<ActionRow>() is not null || button.FindAncestorOfType<DiagramView>() is not null || button.Classes.Contains(PressedByEnter))
        && (((e.Key, e.KeyModifiers) == (Key.Enter, KeyModifiers.None) && button.Classes.Contains(":focus-visible"))
            || (ActionMenuButton.IsOpenKey(e) && button.FindAncestorOfType<ActionMenuButton>() is not null));

    private static bool InFindBox(object? source) =>
        source is Visual visual && visual.GetSelfAndVisualAncestors().Any(v => v is FindBox);

    // A click or the keyboard focus in a pane focuses that pane; the keyboard focus is moved into it too, so the keys
    // that follow come from where the user is.
    private static void Follow(PaneFrame frame, Pane pane, Func<IPanePage?> page)
    {
        frame.AddHandler(
            InputElement.PointerPressedEvent,
            (_, _) =>
            {
                if (page() is { } current)
                {
                    current.Panes.Follow(current.Panes.WindowPaneOf(pane));
                    var focused = TopLevel.GetTopLevel(frame)?.FocusManager?.GetFocusedElement() as Visual;
                    if (!IsWithin(frame, focused))
                    {
                        frame.Focus(NavigationMethod.Pointer);
                    }
                }
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        frame.AddHandler(InputElement.GotFocusEvent, (_, _) => page()?.Panes.Follow(page()!.Panes.WindowPaneOf(pane)), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    // The nearest escape command on the focused element or above it, else on a shown control inside it (a pane's frame).
    private static ICommand? EscapeCommandFor(Visual? source)
    {
        for (var visual = source; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Control control && GetEscapeCommand(control) is { } command)
            {
                return command.CanExecute(null) ? command : null;
            }
        }

        return source?.GetVisualDescendants()
            .OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(GetEscapeCommand)
            .FirstOrDefault(c => c?.CanExecute(null) == true);
    }

    private static bool IsWithin(Visual frame, Visual? element) =>
        element is not null && (ReferenceEquals(element, frame) || element.FindAncestorOfType<PaneFrame>() is { } owner && ReferenceEquals(owner, frame));

    /// <summary>How far a key moves the selection: j or Down one row on, k or Up one row back, else 0.</summary>
    public static int MoveFor(Key key, KeyModifiers modifiers) => PaneKeys.MoveFor(key, modifiers);

    /// <summary>The copy action a key starts: Ctrl+C copies the id, Ctrl+Shift+C the link; else null.</summary>
    public static string? CopyFor(Key key, KeyModifiers modifiers) => PaneKeys.CopyFor(key, modifiers);

    private enum TextSelection
    {
        None,

        /// <summary>The control the key goes to holds selected text and copies it itself.</summary>
        InFocus,

        /// <summary>A Markdown view of the page holds selected text but not the focus (it may not keep it after a drag).</summary>
        Elsewhere,
    }

    private static TextSelection SelectedText(Control root, object? source)
    {
        if (source is SelectableTextBlock block && !string.IsNullOrEmpty(block.SelectedText))
        {
            return TextSelection.InFocus;
        }

        if ((source as Visual)?.FindAncestorOfType<MarkdownView>(includeSelf: true) is { HasTextSelection: true })
        {
            return TextSelection.InFocus;
        }

        // A log copies its own selected lines (LogLines handles Ctrl+C); a diff its selected text (DiffView.SelectedText).
        if (source is DiffView { HasSelection: true }
            || (source as Visual)?.FindAncestorOfType<LogView>(includeSelf: true) is { HasTextSelection: true })
        {
            return TextSelection.InFocus;
        }

        return root.GetVisualDescendants().OfType<MarkdownView>().Any(m => m.IsEffectivelyVisible && m.HasTextSelection)
            || root.GetVisualDescendants().OfType<DiffView>().Any(d => d.IsEffectivelyVisible && d.HasSelection)
            ? TextSelection.Elsewhere
            : TextSelection.None;
    }

    // Keeps the keyboard focus (and its ring) on the selected row when the selection moves to another list.
    /// <summary>Gives the keyboard focus to the list item that shows <paramref name="row"/> (if a list shows it).</summary>
    public static void FocusRow(Control root, object row)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(row);
        foreach (var list in root.GetVisualDescendants().OfType<ListBox>())
        {
            if (TryFocusRow(list, row, NavigationMethod.Directional))
            {
                return;
            }
        }
    }

    private static bool FocusSelectedRow(Control frame, NavigationMethod method)
    {
        foreach (var list in frame.GetVisualDescendants().OfType<ListBox>())
        {
            var row = ListSelection.GetRows(list) is { } selection ? selection.SelectedItem : list.SelectedItem;
            if (row is not null && TryFocusRow(list, row, method))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryFocusRow(ListBox list, object row, NavigationMethod method)
    {
        if (!list.IsEffectivelyVisible || !list.Items.Contains(row))
        {
            return false;
        }

        if (list.ContainerFromItem(row) is null)
        {
            list.ScrollIntoView(row);
            // A virtualized row can be realized during the layout pass after scrolling.
            list.UpdateLayout();
        }

        if (list.ContainerFromItem(row) is not { } container)
        {
            return false;
        }

        var focused = container.Focus(method);
        container.BringIntoView();
        return focused;
    }
}
