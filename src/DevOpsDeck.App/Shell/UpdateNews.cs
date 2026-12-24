using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What the window says of a new version outside Settings: a message once per version, and a dot on Settings' rail button
/// for as long as the version is on offer; the same for an update that did not come in, until the person has seen why. It
/// never takes the keyboard focus.
/// </summary>
public sealed partial class UpdateNews : ObservableObject
{
    private readonly MainWindowViewModel _shell;
    private readonly UpdateService _updates;

    // Whether the message is of an update that did not come in.
    private bool _saysEnd;

    internal UpdateNews(MainWindowViewModel shell)
    {
        _shell = shell;
        _updates = shell.Services.Updates;
        _updates.Changed += (_, _) =>
        {
            Mark();
            // Once the card was seen, what it says is not turned into news of a version.
            Message = Message is null || (_saysEnd && !_updates.IsUntold) ? null : Read();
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
            item.Note = NoteOf(_updates);
        }
    }

    /// <summary>What a dot means, or null for none; it does not read the key.</summary>
    internal static string? NoteOf(UpdateService updates) =>
        updates.IsUntold ? "The new version was not installed" : updates.HasOffer ? "A new version is out" : null;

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
        (_saysEnd = _updates.IsUntold)
            ? new UpdateMessage("The new version was not installed", $"You have {AppVersion.Current}, as before", "See why")
            : _updates.State is { Offer: { } offer } state
            ? state.Phase == UpdatePhase.Ready
                ? new UpdateMessage($"Version {offer.Version} is ready", "Install it in Settings › About when it suits you")
                : new UpdateMessage($"Version {offer.Version} is out", $"You have {AppVersion.Current}")
            : null;
}

/// <summary>The message's two lines, and its button to Settings › About.</summary>
public sealed record UpdateMessage(string Title, string Detail, string Button = "What is new");
