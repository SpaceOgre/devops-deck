using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>The diagram shown large over the window, if one is, and copying a diagram's text. It is modal, as the dialogs are.</summary>
public sealed partial class DiagramLarge(ActionPipeline actions, Func<string, Task<bool>> copy) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(CanBrowse))]
    public partial DiagramRequest? Current { get; private set; }

    public bool IsOpen => Current is not null;

    /// <summary>Whether the page the diagram is on has an address.</summary>
    public bool CanBrowse => Current?.Browse is not null;

    public void Open(DiagramRequest request) => Current = request;

    [RelayCommand]
    public void Close() => Current = null;

    /// <summary>Puts a diagram's text on the clipboard; a toast says so.</summary>
    public Task CopyAsync(DiagramRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return actions.RunAsync(ActionRequest.Copy("the diagram's text", request.Written, "Copied the diagram's text", copy));
    }

    [RelayCommand]
    private Task CopyShown() => Current is { } current ? CopyAsync(current) : Task.CompletedTask;

    [RelayCommand]
    private void Browse() => Current?.Browse?.Invoke();
}
