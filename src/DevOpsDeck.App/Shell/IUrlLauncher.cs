using Avalonia.Controls;

namespace DevOpsDeck.App.Shell;

/// <summary>Opens a web page in the user's browser, behind an interface so view models stay free of Avalonia.</summary>
public interface IUrlLauncher
{
    /// <summary>Opens <paramref name="uri"/>; returns whether the OS accepted it.</summary>
    Task<bool> OpenAsync(Uri uri);
}

/// <summary><see cref="IUrlLauncher"/> through the window's Avalonia launcher (the OS default browser).</summary>
internal sealed class TopLevelUrlLauncher(Func<TopLevel?> topLevel) : IUrlLauncher
{
    public Task<bool> OpenAsync(Uri uri) =>
        topLevel() is { } top ? top.Launcher.LaunchUriAsync(uri) : Task.FromResult(false);
}

/// <summary>
/// Fixture mode's launcher: fixture links point at an invented organisation, so it prints the address to stderr
/// instead of opening a browser.
/// </summary>
internal sealed class ConsoleUrlLauncher : IUrlLauncher
{
    public Task<bool> OpenAsync(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Console.Error.WriteLine($"Fixture mode: would open {uri.AbsoluteUri}");
        return Task.FromResult(true);
    }
}
