using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The tray icon through Avalonia's own <c>TrayIcon</c> (Shell_NotifyIcon on Windows; macOS's status bar, untested):
/// created on first <see cref="Show"/>, with the app's icon. Use on the UI thread.
/// </summary>
internal sealed class AvaloniaTrayIcon(Application application) : ITrayIcon
{
    private TrayIcon? _icon;

    public event EventHandler? Clicked;

    public void Show(TrayState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_icon is null)
        {
            using var stream = AssetLoader.Open(new Uri("avares://DevOpsDeck/Assets/AppIcon.ico"));
            _icon = new TrayIcon { Icon = new WindowIcon(stream) };
            _icon.Clicked += OnClicked;
            TrayIcon.SetIcons(application, [_icon]);
        }

        var menu = new NativeMenu();
        foreach (var line in state.Menu)
        {
            if (line.IsSeparator)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
                continue;
            }

            var item = new NativeMenuItem(line.Header) { IsEnabled = line.IsEnabled };
            var click = line.Click!;
            item.Click += (_, _) => click();
            menu.Items.Add(item);
        }

        _icon.ToolTipText = state.ToolTip;
        _icon.Menu = menu;
        _icon.IsVisible = true;
    }

    public void Hide()
    {
        _icon?.IsVisible = false;
    }

    /// <summary>Removes the icon from the notification area at once (exit, and the crash path as far as it runs).</summary>
    public void Dispose()
    {
        if (_icon is not { } icon)
        {
            return;
        }

        _icon = null;
        icon.Clicked -= OnClicked;
        icon.IsVisible = false;
        icon.Dispose();
        TrayIcon.SetIcons(application, []);
    }

    private void OnClicked(object? sender, EventArgs e) => Clicked?.Invoke(this, EventArgs.Empty);
}
