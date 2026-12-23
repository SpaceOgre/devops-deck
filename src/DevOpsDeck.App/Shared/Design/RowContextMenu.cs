using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>
/// The right-click menu of a list row (and the menu key, or Shift+F10, on the focused row): Copy id, Copy link and Open in
/// browser, for every kind of row a page lists. It selects the row first, as a click does, so the commands act on the
/// row the menu was opened on through the page's own actions (<c>copy-id</c>, <c>copy-link</c>, <c>open</c>), with their
/// checks and toasts; the menu closes when another row is selected under it. Attached by <see cref="ListKeyboard.Attach"/> to a page's view; it applies to every list whose
/// selection is shown with <see cref="ListSelection"/>.
/// </summary>
public static class RowContextMenu
{
    /// <summary>The menu's entries: header, key hint and the action it starts.</summary>
    public static IReadOnlyList<(string Header, string? Gesture, string Action)> Entries { get; } =
    [
        ("Copy id", CopyActions.IdShortcut, CopyActions.IdName),
        ("Copy link", CopyActions.LinkShortcut, CopyActions.LinkName),
        ("Open in browser", "Enter", OpenAction),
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
                var menu = Create(name => rows.SelectedItem == item && startAction(name));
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
    public static ContextMenu Create(Func<string, bool> startAction)
    {
        ArgumentNullException.ThrowIfNull(startAction);
        var menu = new ContextMenu();
        foreach (var (header, gesture, action) in Entries)
        {
            var entry = new MenuItem { Header = header, InputGesture = gesture is null ? null : KeyGesture.Parse(gesture) };
            entry.Click += (_, _) => startAction(action);
            menu.Items.Add(entry);
        }

        MenuKeys.Attach(menu, () => menu.PlacementTarget ?? menu.Parent as Visual);

        return menu;
    }
}
