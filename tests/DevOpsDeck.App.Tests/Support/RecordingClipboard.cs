using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>Records the text the app would put on the clipboard.</summary>
internal sealed class RecordingClipboard : ITextClipboard
{
    public List<string> Copied { get; } = [];

    public Task<bool> SetTextAsync(string text)
    {
        Copied.Add(text);
        return Task.FromResult(true);
    }
}
