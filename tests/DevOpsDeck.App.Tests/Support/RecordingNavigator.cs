using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>An <see cref="INavigator"/> that records the page navigated to and the actions started.</summary>
internal sealed class RecordingNavigator : INavigator
{
    public string? CurrentPageKey { get; private set; }

    public object? CurrentPage { get; set; }

    public void NavigateTo(string pageKey) => CurrentPageKey = pageKey;

    public List<string> StartedActions { get; } = [];

    public bool StartAction(string name)
    {
        StartedActions.Add(name);
        return true;
    }

    public List<ItemRef> OpenedBeside { get; } = [];

    public IItemTab? OpenBeside(ItemRef item)
    {
        OpenedBeside.Add(item);
        return null;
    }
}
