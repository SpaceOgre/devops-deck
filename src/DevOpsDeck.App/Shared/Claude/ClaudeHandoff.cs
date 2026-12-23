using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Shared.Claude;

/// <summary>
/// What a feature needs of "Send to Claude": the dialog the window draws (one at a time) and the overflow files.
/// Nothing here is sent to Azure DevOps.
/// </summary>
public sealed partial class ClaudeHandoff(
    SettingsStore settings, LocalCheckouts checkouts, HandoffFiles files, ITextClipboard clipboard, IAppLog log) : ObservableObject
{
    public HandoffFiles Files { get; } = files;

    public LocalCheckouts Checkouts { get; } = checkouts;

    /// <summary>The dialog shown, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial SendToClaudeViewModel? Current { get; private set; }

    public bool IsOpen => Current is not null;

    /// <summary>Shows the dialog; false when one of it, or the link-a-folder dialog, is already open.</summary>
    public bool Open(ClaudeMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (IsOpen || Checkouts.Prompt.IsOpen)
        {
            return false;
        }

        var dialog = new SendToClaudeViewModel(material, settings.Current.ClaudeOptions, Checkouts, Files, clipboard, log);
        dialog.Closed += (_, _) =>
        {
            if (ReferenceEquals(Current, dialog))
            {
                Current = null;
            }
        };
        Current = dialog;
        return true;
    }

    /// <summary>Closes the dialog without doing anything (another connection).</summary>
    public void Close() => Current?.Cancel();
}
