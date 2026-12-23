using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>What the side pane shows in place of an item this person may not see: why, and the item's page in the browser.</summary>
public sealed class ItemRefusal(string text, Func<Task>? openInBrowser)
{
    public string Text { get; } = text;

    /// <summary>Whether the item's address is known; it is not for a pull request named by its number alone.</summary>
    public bool CanOpen => openInBrowser is not null;

    public IAsyncRelayCommand OpenCommand { get; } = new AsyncRelayCommand(openInBrowser ?? (() => Task.CompletedTask));
}
