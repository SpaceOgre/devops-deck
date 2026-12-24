using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Shell;

/// <summary>One icon on the rail.</summary>
public sealed partial class RailItemViewModel(
    string key,
    string title,
    string iconKey,
    string? shortcut,
    IRelayCommand<string> navigate) : ObservableObject
{
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>What there is to see on the page, for the tooltip and a screen reader: with it the button has a dot. Null for nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    public partial string? Note { get; set; }

    public string Key { get; } = key;

    public string Title { get; } = title;

    public string IconKey { get; } = iconKey;

    /// <summary>The tooltip: the title, what there is to see and the shortcut, if any.</summary>
    public string ToolTip => (Note is null ? Title : $"{Title}: {Note}") + (shortcut is null ? string.Empty : $" ({shortcut})");

    public IRelayCommand<string> Navigate { get; } = navigate;
}
