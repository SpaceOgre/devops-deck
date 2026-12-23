using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>An <see cref="ITrayIcon"/> that records what it was asked to show; nothing real is created.</summary>
internal sealed class RecordingTrayIcon : ITrayIcon
{
    public event EventHandler? Clicked;

    public TrayState? Shown { get; private set; }

    public bool IsVisible => Shown is not null;

    public bool Disposed { get; private set; }

    public void Show(TrayState state) => Shown = state;

    public void Hide() => Shown = null;

    public void Dispose()
    {
        Disposed = true;
        Shown = null;
    }

    /// <summary>A click on the icon itself.</summary>
    public void Click() => Clicked?.Invoke(this, EventArgs.Empty);

    /// <summary>A click on the menu line whose text starts with <paramref name="header"/>.</summary>
    public void Choose(string header) => Shown!.Menu.Single(m => m.Header.StartsWith(header, StringComparison.Ordinal)).Click!();

    public IEnumerable<string> Headers => Shown?.Menu.Where(m => !m.IsSeparator).Select(m => m.Header) ?? [];
}
