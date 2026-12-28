using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Support;

internal sealed class NullFileDialogs : IFileDialogs
{
    public string? Next { get; set; }

    /// <summary>The path <see cref="SaveFileAsync"/> answers with; null: cancelled.</summary>
    public string? NextSave { get; set; }

    /// <summary>With it <see cref="SaveFileAsync"/> answers with the suggested name in this folder, as a person who changes nothing.</summary>
    public string? SaveIn { get; set; }

    /// <summary>The name the last save dialog suggested.</summary>
    public string? SuggestedName { get; private set; }

    /// <summary>The folder <see cref="PickFolderAsync"/> answers with; null: cancelled.</summary>
    public string? NextFolder { get; set; }

    public Task<string?> PickFolderAsync(string title) => Task.FromResult(NextFolder);

    public Task<string?> PickFileAsync(string title, string filterName, IReadOnlyList<string> patterns) => Task.FromResult(Next);

    public Task<string?> SaveFileAsync(string title, string suggestedName, string filterName, IReadOnlyList<string> patterns)
    {
        SuggestedName = suggestedName;
        return Task.FromResult(SaveIn is null ? NextSave : Path.Combine(SaveIn, suggestedName));
    }
}
