using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>Records the folders it was asked to open instead of opening them.</summary>
internal sealed class RecordingFolderLauncher : IFolderLauncher
{
    public List<string> Opened { get; } = [];

    public Task<bool> OpenFolderAsync(string path)
    {
        Opened.Add(path);
        return Task.FromResult(true);
    }
}
