namespace DevOpsDeck.App.Shell;

/// <summary>Native file dialogs, behind an interface so view models stay free of Avalonia and testable.</summary>
public interface IFileDialogs
{
    /// <summary>Asks for one file; returns its local path, or null when cancelled.</summary>
    Task<string?> PickFileAsync(string title, string filterName, IReadOnlyList<string> patterns);

    /// <summary>
    /// Asks where to save a file, starting with <paramref name="suggestedName"/>; returns the local path chosen, or null
    /// when cancelled. The caller writes the file.
    /// </summary>
    Task<string?> SaveFileAsync(string title, string suggestedName, string filterName, IReadOnlyList<string> patterns);

    /// <summary>Asks for one folder; returns its local path, or null when cancelled.</summary>
    Task<string?> PickFolderAsync(string title);
}

/// <summary>
/// Fixture mode's dialogs: opening a file asks as usual; saving one asks nothing (a screenshot run must not wait on a
/// dialog) and gives a path in the temporary data folder's <c>exports</c>, printed to stderr.
/// </summary>
internal sealed class FixtureFileDialogs(IFileDialogs inner, string exportsFolder) : IFileDialogs
{
    public Task<string?> PickFileAsync(string title, string filterName, IReadOnlyList<string> patterns) =>
        inner.PickFileAsync(title, filterName, patterns);

    public Task<string?> PickFolderAsync(string title) => inner.PickFolderAsync(title);

    public Task<string?> SaveFileAsync(string title, string suggestedName, string filterName, IReadOnlyList<string> patterns)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(suggestedName);
        Directory.CreateDirectory(exportsFolder);
        var path = Path.Combine(exportsFolder, Path.GetFileName(suggestedName));
        Console.Error.WriteLine($"Fixture mode: would ask where to save {suggestedName}; writing {path}");
        return Task.FromResult<string?>(path);
    }
}
