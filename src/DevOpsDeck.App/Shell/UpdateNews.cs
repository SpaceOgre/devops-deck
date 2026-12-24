using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What the window says of a new version outside Settings: a message once per version, and a dot on Settings' rail button
/// for as long as the version is on offer. It never takes the keyboard focus.
/// </summary>
public sealed partial class UpdateNews : ObservableObject
{
    private readonly MainWindowViewModel _shell;
    private readonly UpdateService _updates;

    internal UpdateNews(MainWindowViewModel shell)
    {
        _shell = shell;
        _updates = shell.Services.Updates;
        _updates.Changed += (_, _) =>
        {
            Mark();
            Message = Message is null || !_updates.HasOffer ? null : Read();
        };
        _updates.Found += (_, _) => Message = Read();
    }

    /// <summary>The message shown, or null.</summary>
    [ObservableProperty]
    public partial UpdateMessage? Message { get; private set; }

    /// <summary>Sets the dot; also for a rail built again.</summary>
    internal void Mark()
    {
        foreach (var item in _shell.RailTop.Concat(_shell.RailBottom).Where(i => i.Key == MainWindowViewModel.SettingsPage))
        {
            item.Note = _updates.HasOffer ? "A new version is out" : null;
        }
    }

    [RelayCommand]
    private void Dismiss() => Message = null;

    [RelayCommand]
    private void ShowNew()
    {
        Dismiss();
        _shell.NavigateTo(MainWindowViewModel.SettingsPage);
        _shell.StartAction("tab:about");
    }

    private UpdateMessage? Read() =>
        _updates.State is { Offer: { } offer } state
            ? state.Phase == UpdatePhase.Ready
                ? new UpdateMessage($"Version {offer.Version} is ready", "Install it in Settings › About when it suits you")
                : new UpdateMessage($"Version {offer.Version} is out", $"You have {AppVersion.Current}")
            : null;
}

/// <summary>The message's two lines.</summary>
public sealed record UpdateMessage(string Title, string Detail);
