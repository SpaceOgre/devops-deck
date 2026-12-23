using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace DevOpsDeck.App.Shell;

/// <summary>Puts text on the clipboard, behind an interface so view models stay free of Avalonia.</summary>
public interface ITextClipboard
{
    /// <summary>Copies <paramref name="text"/>; returns whether the clipboard took it.</summary>
    Task<bool> SetTextAsync(string text);
}

/// <summary><see cref="ITextClipboard"/> through the window's Avalonia clipboard.</summary>
internal sealed class TopLevelClipboard(Func<TopLevel?> topLevel) : ITextClipboard
{
    public async Task<bool> SetTextAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (topLevel()?.Clipboard is not { } clipboard)
        {
            return false;
        }

        await clipboard.SetTextAsync(text);
        return true;
    }
}

/// <summary>
/// Fixture mode's clipboard: fixture mode runs without touching the desktop (agents and screenshots use it), so it keeps
/// the text and prints it to stderr instead of replacing what the user has on the clipboard.
/// </summary>
internal sealed class ConsoleClipboard : ITextClipboard
{
    /// <summary>What was copied last, or null.</summary>
    public string? Last { get; private set; }

    public Task<bool> SetTextAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Last = text;
        Console.Error.WriteLine($"Fixture mode: would copy {text}");
        return Task.FromResult(true);
    }
}
