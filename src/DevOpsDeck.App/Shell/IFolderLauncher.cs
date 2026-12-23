using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace DevOpsDeck.App.Shell;

/// <summary>Opens a folder in the OS file manager, behind an interface so view models stay free of Avalonia.</summary>
public interface IFolderLauncher
{
    /// <summary>Opens <paramref name="path"/> (created first when missing); returns whether the OS accepted it.</summary>
    Task<bool> OpenFolderAsync(string path);
}

/// <summary><see cref="IFolderLauncher"/> through the window's Avalonia launcher (Explorer, Finder).</summary>
internal sealed class TopLevelFolderLauncher(Func<TopLevel?> topLevel) : IFolderLauncher
{
    public Task<bool> OpenFolderAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (topLevel() is not { } top)
        {
            return Task.FromResult(false);
        }

        try
        {
            return top.Launcher.LaunchDirectoryInfoAsync(Directory.CreateDirectory(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(false);
        }
    }
}

/// <summary>Fixture mode's folder launcher: prints the folder it would open to stderr instead of opening it.</summary>
internal sealed class ConsoleFolderLauncher : IFolderLauncher
{
    public Task<bool> OpenFolderAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Console.Error.WriteLine($"Fixture mode: would open the folder {path}");
        return Task.FromResult(true);
    }
}
