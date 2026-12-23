using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>Records the addresses the app would open in the browser.</summary>
internal sealed class RecordingUrlLauncher : IUrlLauncher
{
    public List<Uri> Opened { get; } = [];

    /// <summary>What <see cref="OpenAsync"/> answers: false as if the system had no browser.</summary>
    public bool Succeeds { get; set; } = true;

    public Task<bool> OpenAsync(Uri uri)
    {
        Opened.Add(uri);
        return Task.FromResult(Succeeds);
    }
}
