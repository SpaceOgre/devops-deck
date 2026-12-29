using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>A row that is copied by something else than an id: what the menu's Copy id is then.</summary>
public interface ICopiedByName
{
    /// <summary>The menu's entry: <c>Copy name</c>.</summary>
    string CopyHeader { get; }

    /// <summary>The action it starts: the row's own, whatever Ctrl+C copies where the keyboard is.</summary>
    string CopyAction { get; }
}

/// <summary>A row of a kind that is copied by id, but this one has none (a version not tagged yet): its menu has no Copy id.</summary>
public interface IMayHaveNoId
{
    bool HasNoId { get; }
}

/// <summary>
/// The right-click menu of a list row (and the menu key, or Shift+F10, on the focused row): Copy id, Copy link and Open in
/// browser, for every kind of row a page lists. It selects the row first, as a click does, so the commands act on the
/// row the menu was opened on through the page's own actions (<c>copy-id</c>, or <see cref="ICopiedByName"/>'s, <c>copy-link</c>,
/// <c>open</c>), with their checks and toasts; the menu closes when another row is selected under it. Attached by <see cref="ListKeyboard.Attach"/> to a page's view; it applies to every list whose
/// selection is shown with <see cref="ListSelection"/>.
/// </summary>
public static class RowContextMenu
{
    /// <summary>The menu's entries: header, key hint and the action it starts.</summary>
    public static IReadOnlyList<(string Header, string? Gesture, string Action)> Entries { get; } =
    [
        ("Copy id", CopyActions.IdShortcut, CopyActions.IdName),
        ("Copy link", CopyActions.LinkShortcut, CopyActions.LinkName),
        ("Open in browser", "O", OpenAction),
    ];

    /// <summary>The action name every slice gives Open in browser.</summary>
    public const string OpenAction = MenuEntry.OpenAction;

    /// <param name="root">The page's view.</param>
    /// <param name="startAction">Starts an action by name on the page's selection.</param>
    public static void Attach(Control root, Func<string, bool> startAction)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(startAction);
        root.AddHandler(
            Control.ContextRequestedEvent,
            (_, e) =>
            {
                if (e.Handled
                    || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } container
                    || container.FindAncestorOfType<ListBox>() is not { } list
                    || ListSelection.GetRows(list) is not { } rows
                    || list.ItemFromContainer(container) is not { } item)
                {
                    return;
                }

                rows.SelectRow(item);
                var menu = Create(name => rows.SelectedItem == item && startAction(name), item as ICopiedByName, item is IMayHaveNoId { HasNoId: true });
                void OnSelectionChanged(object? list, EventArgs change)
                {
                    if (rows.SelectedItem != item)
                    {
                        menu.Close();
                    }
                }

                rows.SelectionChanged += OnSelectionChanged;
                menu.Closed += (_, _) => rows.SelectionChanged -= OnSelectionChanged;
                menu.Open(container);
                e.Handled = true;
            },
            RoutingStrategies.Bubble);
    }

    /// <summary>The menu (also drawn by the gallery): each entry starts its action when clicked.</summary>
    /// <param name="startAction">Starts an action by name.</param>
    /// <param name="named">The row, when it is not copied by an id.</param>
    /// <param name="withoutId">The row has nothing that Copy id would copy.</param>
    public static ContextMenu Create(Func<string, bool> startAction, ICopiedByName? named = null, bool withoutId = false)
    {
        ArgumentNullException.ThrowIfNull(startAction);
        var menu = new ContextMenu();
        foreach (var listed in Entries.Where(e => !withoutId || e.Action != CopyActions.IdName))
        {
            var (header, gesture, action) = named is not null && listed.Action == CopyActions.IdName
                ? (named.CopyHeader, listed.Gesture, named.CopyAction)
                : listed;
            var entry = new MenuItem { Header = header, InputGesture = gesture is null ? null : KeyGesture.Parse(gesture) };
            entry.Click += (_, _) => startAction(action);
            menu.Items.Add(entry);
        }

        MenuKeys.Attach(menu, () => menu.PlacementTarget ?? menu.Parent as Visual);

        return menu;
    }
}
