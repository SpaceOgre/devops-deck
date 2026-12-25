using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Settings;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The start's <c>--action</c>: opens the action's confirm dialog once the page has loaded; nothing is sent unless confirmed (a
/// direct action, sent without a dialog, runs only in fixture mode: <see cref="AppArguments.RefusedAction"/>). Several actions
/// separated by commas run in order (<c>select-work-item,next-state</c>), each once what the one before it loads is in (selecting
/// a pull request loads its threads, which reply then acts on).
/// </summary>
internal sealed class StartActions(Window window, MainWindowViewModel shell, AppArguments arguments, bool fixtureMode)
{
    /// <summary>The <c>--action</c> that opens every Markdown <c>&lt;details&gt;</c> section shown (for a screenshot).</summary>
    public const string OpenDetailsAction = "open-details";

    /// <summary>The <c>--action</c> that opens a person's card (<c>person-card</c>, <c>person-card:Noor Sample</c>), for a screenshot.</summary>
    public const string PersonCardAction = "person-card";

    /// <summary>Runs them once the window is there, as a start after an update needs (<see cref="AppStart.AtAbout"/>).</summary>
    public void RunWhenOpened()
    {
        if (arguments.Action is null)
        {
            return;
        }

        window.Opened += OnOpened;

        async void OnOpened(object? sender, EventArgs e)
        {
            // Once: a window that comes back from the tray opens again.
            window.Opened -= OnOpened;
            await RunAsync();
        }
    }

    /// <summary>Runs them, if any; completes once the page has loaded all.</summary>
    public async Task RunAsync()
    {
        var names = (arguments.Action ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names is not [var first, ..] || !IsAtHand(first))
        {
            await shell.WhenIdleAsync();
        }

        foreach (var name in names)
        {
            await RunAsync(name);

            // An action that loads (Connect's "connect", a selection) is waited for too.
            await shell.WhenIdleAsync();
        }
    }

    // A page of Settings needs nothing that is loaded, which may take long without a network.
    private bool IsAtHand(string name) =>
        shell.CurrentPage is SettingsViewModel && name.StartsWith(SettingsViewModel.TabActionPrefix, StringComparison.OrdinalIgnoreCase);

    private async Task RunAsync(string name)
    {
        if (string.Equals(name, ShellActions.MentionSuggestActionName, StringComparison.OrdinalIgnoreCase))
        {
            // The dialog takes the focus once it is laid out, which would close the list opened before that.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        }

        if (string.Equals(name, OpenDetailsAction, StringComparison.OrdinalIgnoreCase))
        {
            // A view action, not a page's: opens every <details> section shown, as clicks would.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            foreach (var details in window.GetVisualDescendants().OfType<Shared.Design.Controls.MarkdownDetails>())
            {
                details.IsExpanded = true;
            }
        }
        else if (name.StartsWith(PersonCardAction, StringComparison.OrdinalIgnoreCase)
            && (name.Length == PersonCardAction.Length || name[PersonCardAction.Length] == ':'))
        {
            // A view action: opens the card of the first person mention shown, or of the mention or avatar
            // of that name, as a click would.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var who = name.Length > PersonCardAction.Length ? name[(PersonCardAction.Length + 1)..] : null;
            if (!await PersonCardArgument.OpenAsync(window, who))
            {
                Console.Error.WriteLine($"{AppArguments.ActionArgument}: no person mention or avatar '{who}' is shown to open a card for.");
            }
        }
        else if (AppArguments.RefusedAction(name, fixtureMode) is { } refused)
        {
            Console.Error.WriteLine(refused);
        }
        else if (!shell.StartAction(name))
        {
            Console.Error.WriteLine($"{AppArguments.ActionArgument}: the page has no action '{name}' it can start now.");
        }
    }
}
